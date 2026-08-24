using System.Diagnostics;

namespace OpenTrueView.Probe;

/// <summary>What one captured run produced. <c>Output</c> is stdout, byte for byte.</summary>
public sealed record FfmpegRun(byte[] Output, string Errors, bool TimedOut, int ExitCode)
{
    public bool ProducedOutput => Output.Length > 0;
}

/// <summary>
/// Runs FFmpeg (or ffprobe) as a subprocess and captures what came back, with a timeout that
/// actually kills it.
///
/// <para>This block existed five times - the frame server, the thumbnail renderer, the snapshot
/// scaler, the export cutter and the zone-frame decoder - and <b>only two of the five had the
/// timeout and the kill</b>. A wedged FFmpeg therefore pinned the hottest path (a snapshot, polled
/// up to five times a second per camera) and the slowest (an export somebody is waiting on), and
/// the process was never killed. One implementation means the safety is structural rather than a
/// pattern each caller has to remember, which is how three of them came not to have it.</para>
///
/// <para><b>The ordering inside is load-bearing.</b> Stdout and stderr are being drained before
/// stdin is written, or a run whose output outgrows the pipe buffer deadlocks against its own
/// input; and a partial stdin write is tolerated rather than fatal, because a decoder asked for
/// one frame closes its input the moment it has enough - the output decides whether the run
/// worked, never the write.</para>
///
/// <para>Null means the process could not be started at all - FFmpeg off the PATH - which is a
/// different fact from a run that started and produced nothing, and callers that can explain it
/// should (the licence rule: FFmpeg is a subprocess, never linked).</para>
/// </summary>
public static class FfmpegCapture
{
    /// <summary>Arguments as one string, the way most call sites already quote them.</summary>
    public static Task<FfmpegRun?> RunAsync(
        string arguments, TimeSpan timeout, CancellationToken ct,
        byte[]? stdin = null, string exe = "ffmpeg") =>
        RunCoreAsync(new ProcessStartInfo(exe, arguments), timeout, ct, stdin);

    /// <summary>
    /// Arguments as a list, through <see cref="ProcessStartInfo.ArgumentList"/> - for callers
    /// passing paths they did not build, where hand-quoting is the bug waiting to happen.
    /// </summary>
    public static Task<FfmpegRun?> RunAsync(
        string exe, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe);
        foreach (var arg in arguments) psi.ArgumentList.Add(arg);
        return RunCoreAsync(psi, timeout, ct, stdin: null);
    }

    private static async Task<FfmpegRun?> RunCoreAsync(
        ProcessStartInfo psi, TimeSpan timeout, CancellationToken ct, byte[]? stdin)
    {
        psi.RedirectStandardInput = stdin is not null;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;

        Process? started;
        try { started = Process.Start(psi); }
        catch { return null; }
        if (started is null) return null;

        using var p = started;
        using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
        window.CancelAfter(timeout);

        var output = new MemoryStream();
        var copy = p.StandardOutput.BaseStream.CopyToAsync(output, window.Token);
        var errors = p.StandardError.ReadToEndAsync(window.Token);

        try
        {
            if (stdin is not null)
            {
                try
                {
                    await p.StandardInput.BaseStream.WriteAsync(stdin, window.Token);
                    await p.StandardInput.BaseStream.FlushAsync(window.Token);
                }
                catch (IOException) { /* it had enough before the end of the input */ }

                p.StandardInput.Close();
            }

            await copy;
            await p.WaitForExitAsync(window.Token);
        }
        catch (OperationCanceledException)
        {
            // The kill is the whole point of the timeout: without it the process outlives the
            // caller and goes on holding the file - or a core - for nobody. A caller that gave
            // up unwinds as cancellation, the way it always did; only the timeout is a result.
            try { p.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw;
            return new FfmpegRun([], "", TimedOut: true, ExitCode: -1);
        }

        string err;
        try { err = (await errors).Trim(); } catch { err = ""; }

        return new FfmpegRun(output.ToArray(), err, TimedOut: false, p.ExitCode);
    }
}
