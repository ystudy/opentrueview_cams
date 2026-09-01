using System.Text;
using System.Text.Json;

namespace OpenTrueView.Probe;

/// <summary>
/// Reolink's own HTTP API, as far as moving a camera needs it.
///
/// <para><b>Why this exists at all is the whole finding.</b> The four RLC-423 domes on this fleet
/// have real motors - 360 degrees of pan, saved preset positions somebody aimed by hand - and
/// their ONVIF lists <b>no PTZ service whatsoever</b>. Meanwhile cam-17, a fixed dome in an
/// office, advertises a full ONVIF PTZ node with every axis and 255 preset slots. So on this fleet
/// ONVIF is wrong about movement <i>in both directions</i>, and a PTZ feature that spoke only
/// ONVIF would drive the camera that cannot move and refuse the four that can.</para>
///
/// <para>That is the same lesson this project has already paid for four times on these exact
/// units - they accept encoder writes and ignore them, discard clock writes entirely, publish no
/// ONVIF events, and answer ONVIF on port 8000 - and it is why <see cref="CameraPtz"/> chooses
/// by asking rather than by matching a model string.</para>
///
/// <para><b>The credential goes in a token, never in the URL.</b> Reolink accepts
/// <c>?user=&amp;password=</c> as query parameters and that is the shortest way to make this work;
/// it is also the exact fault this project found on cam-17 and went to trouble to strip, because
/// URLs land in logs, in histories and in <c>Referer</c> headers on both ends. One extra round
/// trip buys a credential that does not.</para>
/// </summary>
public sealed class ReolinkPtz(string host, string user, string pass) : IAsyncDisposable
{
    // Port 80, always, and never the ONVIF port. These cameras serve ONVIF on 8000 and their own
    // API on 80, so reusing the stored ONVIF port - the obvious shortcut, since it is right there
    // in the config - would send every one of these calls somewhere that is not the API. The same
    // trap CameraWeb documents for the camera's web UI.
    private readonly string _endpoint = $"http://{host}/cgi-bin/api.cgi";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private string? _token;
    private DateTimeOffset _expires = DateTimeOffset.MinValue;

    /// <summary>What a camera says about its own movement, in Reolink's vocabulary.</summary>
    public sealed record Ability(int PtzType, bool Control, bool Presets)
    {
        /// <summary>
        /// Reolink encodes the kind of head in the ability <i>version</i> rather than in a value:
        /// 0 is a fixed camera, 1 zoom and focus only, 2 a full pan/tilt/zoom head, 3 pan/tilt
        /// with no optical zoom. The RLC-423 answers 2.
        /// </summary>
        public bool PanTilts => PtzType is 2 or 3;
        public bool Zooms => PtzType is 1 or 2;
        public bool Moves => PanTilts || Zooms;

        public string Describe => PtzType switch
        {
            0 => "fixed - no head",
            1 => "zoom and focus only",
            2 => "pan, tilt and zoom",
            3 => "pan and tilt, no optical zoom",
            _ => $"an unfamiliar head (ptzType {PtzType})"
        };
    }

    // ---------------------------------------------------------------- asking

    public async Task<Ability?> GetAbilityAsync(CancellationToken ct = default)
    {
        var body = await CallAsync("GetAbility",
            new { User = new { userName = user } }, ct);

        if (body is null) return null;

        if (!body.Value.TryGetProperty("value", out var value) ||
            !value.TryGetProperty("Ability", out var ability) ||
            !ability.TryGetProperty("abilityChn", out var chans) ||
            chans.GetArrayLength() == 0)
            return null;

        var chan = chans[0];

        return new Ability(
            PtzType: Ver(chan, "ptzType"),
            Control: Permit(chan, "ptzCtrl") > 0,
            Presets: Permit(chan, "ptzPreset") > 0);
    }

    /// <summary>The preset positions already stored on the camera, and only the ones in use.</summary>
    public async Task<List<PtzPreset>> GetPresetsAsync(CancellationToken ct = default)
    {
        var body = await CallAsync("GetPtzPreset", new { channel = 0 }, ct);
        var presets = new List<PtzPreset>();

        if (body is null ||
            !body.Value.TryGetProperty("value", out var value) ||
            !value.TryGetProperty("PtzPreset", out var list))
            return presets;

        foreach (var p in list.EnumerateArray())
        {
            // A camera reports every slot it has, used or not - 64 of them here. An unused slot is
            // not a preset, and listing all 64 would bury the three somebody actually saved.
            if (!p.TryGetProperty("enable", out var on) || on.GetInt32() == 0) continue;

            var id = p.TryGetProperty("id", out var i) ? i.GetInt32().ToString() : null;
            if (id is null) continue;

            presets.Add(new PtzPreset(id,
                p.TryGetProperty("name", out var n) ? n.GetString() ?? id : id));
        }

        return presets;
    }

    // ---------------------------------------------------------------- moving

    /// <summary>
    /// Starts a move. Like ONVIF's continuous move, <b>this runs until it is stopped</b> - there
    /// is no duration in the request at all, not even one the camera might honour, so the caller's
    /// stop is the only thing that ends it.
    /// </summary>
    public async Task MoveAsync(PtzDirection direction, double speed, CancellationToken ct = default)
    {
        var op = direction switch
        {
            PtzDirection.Left  => "Left",
            PtzDirection.Right => "Right",
            PtzDirection.Up    => "Up",
            PtzDirection.Down  => "Down",
            PtzDirection.In    => "ZoomInc",
            PtzDirection.Out   => "ZoomDec",
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };

        await CallAsync("PtzCtrl", new { channel = 0, op, speed = Speed(speed) }, ct);
    }

    public async Task StopAsync(CancellationToken ct = default) =>
        await CallAsync("PtzCtrl", new { channel = 0, op = "Stop" }, ct);

    public async Task GotoPresetAsync(string preset, CancellationToken ct = default) =>
        await CallAsync("PtzCtrl",
            new { channel = 0, op = "ToPos", id = int.TryParse(preset, out var i) ? i : 1, speed = 32 },
            ct);

    /// <summary>
    /// Reolink speed is 1..64, not 0..1. Mapped rather than passed through, because the rest of
    /// this project speaks the ONVIF convention and two speed vocabularies on one control is how
    /// somebody eventually sends 0.5 to a camera that reads it as "stopped".
    /// </summary>
    internal static int Speed(double normalised) =>
        Math.Clamp((int)Math.Round(Math.Clamp(Math.Abs(normalised), 0.05, 1.0) * 64), 1, 64);

    // ---------------------------------------------------------------- plumbing

    private async Task<JsonElement?> CallAsync(string cmd, object param, CancellationToken ct)
    {
        var token = await TokenAsync(ct);

        var payload = JsonSerializer.Serialize(new object[]
        {
            new { cmd, action = 0, param }
        });

        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var resp = await Http.PostAsync($"{_endpoint}?cmd={cmd}&token={token}", content, ct);

        var text = await resp.Content.ReadAsStringAsync(ct);

        using var doc = JsonDocument.Parse(text);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            throw new InvalidOperationException($"{cmd}: the camera answered with no result.");

        var first = doc.RootElement[0];

        // Reolink reports failure in the body with HTTP 200, so the status code settles nothing.
        if (first.TryGetProperty("error", out var err))
        {
            var detail = err.TryGetProperty("detail", out var d) ? d.GetString() : null;
            var code = err.TryGetProperty("rspCode", out var c) ? c.GetInt32() : 0;

            // A token can expire mid-session; one retry with a fresh one, and only one, so an
            // endlessly refused credential cannot become a login loop against a live camera.
            if (code is -6 or -7)
            {
                _token = null;
                return await CallOnceAsync(cmd, param, ct);
            }

            throw new InvalidOperationException($"{cmd}: {detail ?? $"rspCode {code}"}");
        }

        return first.Clone();
    }

    private async Task<JsonElement?> CallOnceAsync(string cmd, object param, CancellationToken ct)
    {
        var token = await TokenAsync(ct);
        var payload = JsonSerializer.Serialize(new object[] { new { cmd, action = 0, param } });

        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var resp = await Http.PostAsync($"{_endpoint}?cmd={cmd}&token={token}", content, ct);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return null;

        var first = doc.RootElement[0];

        if (first.TryGetProperty("error", out var err))
            throw new InvalidOperationException(
                $"{cmd}: {(err.TryGetProperty("detail", out var d) ? d.GetString() : "refused")}");

        return first.Clone();
    }

    /// <summary>
    /// Hands the session back.
    ///
    /// <para><b>Not housekeeping - the camera has a small fixed number of login slots and holds
    /// each one for an hour.</b> Driving this against a real RLC-423 exhausted them in an
    /// afternoon: every command was its own process, so every command logged in and none logged
    /// out, and the camera began answering <c>rspCode -5</c> to every further login. Two moves a
    /// minute for twenty minutes is enough to lock a site out of its own camera until the leases
    /// expire.</para>
    ///
    /// <para>Failure here is swallowed on purpose. A logout that does not land costs a slot for an
    /// hour; an exception thrown out of a dispose would take down the operation that had already
    /// succeeded.</para>
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        var token = _token;
        if (token is null) return;
        _token = null;

        try
        {
            using var content = new StringContent(
                JsonSerializer.Serialize(new object[] { new { cmd = "Logout", action = 0, param = new { } } }),
                Encoding.UTF8, "application/json");

            using var _ = await Http.PostAsync($"{_endpoint}?cmd=Logout&token={token}", content);
        }
        catch { }
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        // Renewed a minute early. A token that expires between the move and the stop would leave a
        // camera turning while the stop is refused, which is the one failure this whole feature is
        // arranged around.
        if (_token is not null && DateTimeOffset.UtcNow < _expires - TimeSpan.FromMinutes(1))
            return _token;

        var payload = JsonSerializer.Serialize(new object[]
        {
            new { cmd = "Login", action = 0, param = new { User = new { userName = user, password = pass } } }
        });

        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var resp = await Http.PostAsync($"{_endpoint}?cmd=Login", content, ct);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));

        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            throw new InvalidOperationException("Login: the camera answered with no result.");

        var first = doc.RootElement[0];

        if (first.TryGetProperty("error", out var err))
            throw new ReolinkLoginException(
                err.TryGetProperty("rspCode", out var rc) && rc.GetInt32() == -5
                    ? "the camera has no login slots left - every session it hands out is held for " +
                      "an hour, so something has been logging in without logging out"
                    : err.TryGetProperty("detail", out var d) ? d.GetString() ?? "refused" : "refused");

        var tok = first.GetProperty("value").GetProperty("Token");

        _token = tok.GetProperty("name").GetString()
            ?? throw new InvalidOperationException("Login returned no token.");

        _expires = DateTimeOffset.UtcNow.AddSeconds(
            tok.TryGetProperty("leaseTime", out var lease) ? lease.GetInt32() : 3600);

        return _token;
    }

    private static int Ver(JsonElement chan, string key) =>
        chan.TryGetProperty(key, out var e) && e.TryGetProperty("ver", out var v) ? v.GetInt32() : 0;

    private static int Permit(JsonElement chan, string key) =>
        chan.TryGetProperty(key, out var e) && e.TryGetProperty("permit", out var p) ? p.GetInt32() : 0;
}

/// <summary>
/// A login the camera refused, as distinct from a camera that has nothing to say about movement.
///
/// <para>It exists so the survey can tell those apart. Rounding "I could not log in" down to
/// "this camera does not move" is the reassuring direction, and it is exactly what this class did
/// on its first outing against a real camera: the login slots ran out and the survey reported four
/// PTZ domes as fixed.</para>
/// </summary>
public sealed class ReolinkLoginException(string message) : Exception(message);
