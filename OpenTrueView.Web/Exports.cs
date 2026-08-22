using OpenTrueView.Probe;
using Microsoft.AspNetCore.Mvc;

namespace OpenTrueView.Web;

public sealed record ExportAsk(
    string? Camera, string? From, string? To, string? Id,
    bool Continuous, bool H264, bool AllowGaps, string? Reason);

/// <summary>
/// Handing a piece of the archive to somebody outside.
///
/// <para><b>An operator's job, not a viewer's.</b> A viewer can already watch all of this, so the
/// restriction is not about who may see the footage - it is that an export is the artefact that
/// leaves the building. It is the thing that ends up attached to a claim or in a case file, it
/// carries a name and a reason, and it costs the machine real work. That is the same line the
/// legal hold sits on, and for the same reason: these two are the pair that turn a recording into
/// evidence somebody can act on.</para>
/// </summary>
public static class Exports
{
    /// <summary>
    /// How many exports may run at once.
    ///
    /// <para>Lower than the frame server's quarter-of-the-machine, and deliberately: an H.264
    /// re-encode of 4K footage will use every core it is given, and the recorder is running on
    /// this box and is the reason the footage exists at all. An export that takes twenty seconds
    /// instead of ten is nobody's problem; a dropped recording frame is.</para>
    /// </summary>
    private static readonly SemaphoreSlim Slots = new(2);

    public static void MapExportEndpoints(this WebApplication app)
    {
        /// What an export would contain, without producing one. The page shows this first, because
        /// the thing worth seeing before you commit is the gap list.
        app.MapPost("/api/export/plan", ([FromBody] ExportAsk ask) =>
        {
            if (Resolve(ask) is not { } plan)
                return Results.BadRequest(new { errors = new[] { "That is not a window or an id." } });

            if (plan.Problems.Count > 0) return Results.BadRequest(new { errors = plan.Problems });

            return Results.Ok(new
            {
                camera = plan.Camera,
                cameraName = plan.CameraName,
                tier = plan.Tier.ToString().ToLowerInvariant(),
                from = plan.From,
                to = plan.To,
                requestedSeconds = (plan.To - plan.From).TotalSeconds,
                coveredSeconds = plan.CoveredSeconds,
                sourceBytes = plan.SourceBytes,
                pieces = plan.Pieces.Select(p => new
                {
                    name = Path.GetFileName(p.Path), p.Started, p.Seconds, p.Bytes
                }),
                gaps = plan.Gaps.Select(g => new { g.From, g.To, g.Seconds, text = g.Describe() }),

                // The page disables its own button on this, and the write path refuses on it too.
                // Both, because a control that is merely hidden is not a rule.
                needsGapAcknowledgement = plan.Gaps.Count > 0
            });
        }).RequireAuthorization(Auth.Operator);

        /// Produces the file and hands it straight back as a download.
        app.MapPost("/api/export", async (
            [FromBody] ExportAsk ask, HttpContext http, ILoggerFactory logs, CancellationToken ct) =>
        {
            var log = logs.CreateLogger("export");

            if (Resolve(ask) is not { } plan)
                return Results.BadRequest(new { errors = new[] { "That is not a window or an id." } });

            if (plan.Problems.Count > 0) return Results.BadRequest(new { errors = plan.Problems });

            // Written to a scratch directory rather than anywhere under the footage root: an
            // export is not footage, and anything living in that tree is walked by the archive,
            // counted by the storage figures and eventually deleted by retention.
            var scratch = Path.Combine(Path.GetTempPath(), $"opentrueview-export-{Guid.NewGuid():N}");
            var name = FileName(plan, ask.H264);
            var output = Path.Combine(scratch, name);

            await Slots.WaitAsync(ct);

            try
            {
                var result = await Export.WriteAsync(
                    OpenTrueViewConfig.Load(), plan, output,
                    ask.H264 ? ExportMode.H264 : ExportMode.Copy,
                    acknowledgeGaps: ask.AllowGaps,
                    by: Auth.NameOf(http.User),
                    reason: ask.Reason,
                    ct: ct);

                log.LogInformation(
                    "export: {Camera} {From:HH:mm:ss}-{To:HH:mm:ss} {Mode} {Mb:0.#} MB for {Who}",
                    plan.Camera, plan.From.LocalDateTime, plan.To.LocalDateTime,
                    result.Mode, result.Bytes / 1024.0 / 1024, Auth.NameOf(http.User));

                // An export is the artefact that leaves the building, so this is the entry that
                // matters most in the whole log: who took what, when, and - crucially - whether
                // they acknowledged that it was spliced across time nothing was recorded.
                EventLog.Write(EventLog.Exported, Auth.ActorOf(http), plan.Camera,
                    $"{plan.From.LocalDateTime:yyyy-MM-dd HH:mm:ss} to {plan.To.LocalDateTime:HH:mm:ss}, " +
                    $"{result.Seconds:0.#}s, {result.Bytes / 1024.0 / 1024:0.#} MB, {result.Mode}" +
                    (plan.Gaps.Count > 0 ? $", SPLICED across {plan.Gaps.Count} gap(s)" : "") +
                    (ask.Reason is { Length: > 0 } ? $" - {ask.Reason}" : ""));

                // DeleteOnClose so the scratch file goes when the response finishes, whether it
                // finished by being downloaded or by the client giving up half way.
                var stream = new FileStream(result.Path, FileMode.Open, FileAccess.Read,
                    FileShare.Read, 64 * 1024, FileOptions.DeleteOnClose | FileOptions.Asynchronous);

                // The manifest travels inside the file, but a header costs nothing and means the
                // page can show what it got without parsing an MP4.
                http.Response.Headers["X-Export-Starts"] = result.Starts.ToString("O");
                http.Response.Headers["X-Export-Seconds"] = result.Seconds.ToString("0.###");
                http.Response.Headers["X-Export-Gaps"] = plan.Gaps.Count.ToString();

                http.Response.RegisterForDispose(new Scratch(scratch, log));

                return Results.File(stream, "video/mp4", name, enableRangeProcessing: false);
            }
            catch (Exception ex)
            {
                try { Directory.Delete(scratch, recursive: true); } catch { }
                log.LogWarning("export: {Message}", ex.Message);
                return Results.BadRequest(new { errors = new[] { ex.Message } });
            }
            finally
            {
                Slots.Release();
            }
        }).RequireAuthorization(Auth.Operator);
    }

    /// <summary>Either a whole clip by id, or a window on a camera.</summary>
    private static ExportPlan? Resolve(ExportAsk ask)
    {
        var config = OpenTrueViewConfig.Load();

        if (ask.Id is { Length: > 0 }) return Export.PlanFor(config, ask.Id);

        if (ask.Camera is not { Length: > 0 } ||
            !DateTimeOffset.TryParse(ask.From, out var from) ||
            !DateTimeOffset.TryParse(ask.To, out var to))
            return null;

        return Export.Plan(config, ask.Camera, from, to,
            ask.Continuous ? ExportTier.Continuous : ExportTier.Clips);
    }

    /// <summary>
    /// What the download is called. It names the camera and the moment, because the alternative is
    /// a folder of files called export.mp4 and somebody having to open each one to tell them apart.
    /// </summary>
    private static string FileName(ExportPlan plan, bool h264) =>
        $"{plan.Camera}-{plan.From.LocalDateTime:yyyyMMdd-HHmmss}" +
        $"{(plan.Tier == ExportTier.Continuous ? "-sub" : "")}{(h264 ? "-h264" : "")}.mp4";

    /// <summary>Removes the scratch directory once the response is done with it.</summary>
    private sealed class Scratch(string path, ILogger log) : IDisposable
    {
        public void Dispose()
        {
            try { Directory.Delete(path, recursive: true); }
            catch (Exception ex) { log.LogDebug("export: could not clear {Path} - {Message}", path, ex.Message); }
        }
    }
}
