using System.Diagnostics;
using System.Text.Json;

namespace G64Mcp;

public sealed class LoadResult
{
    public string File { get; set; } = "";
    public bool Ok { get; set; }
    public string? Root { get; set; }
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public long Ms { get; set; }
    public string? Png { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

/// <summary>Runs Worker in a child process with a timeout; retries without the WPF sync context on deadlock.</summary>
public static class WorkerHost
{
    public static async Task<LoadResult> Run(string mode, string file, string? png, int maxWidth, int timeoutSec, CancellationToken ct)
    {
        var r = await RunOnce(mode, file, true, png, maxWidth, timeoutSec, ct);
        if (r.Root == null && r.Errors.Count == 1 && r.Errors[0].StartsWith("TIMEOUT"))
        {
            var r2 = await RunOnce(mode, file, false, png, maxWidth, timeoutSec, ct);
            r2.Warnings.Add("Load deadlocked with the WPF dispatcher context; loaded without it (some runtime-only controls, e.g. AlarmWorX grid, may then report false errors).");
            return r2;
        }
        return r;
    }

    static async Task<LoadResult> RunOnce(string mode, string file, bool sync, string? png, int maxWidth, int timeoutSec, CancellationToken ct)
    {
        var res = new LoadResult { File = file };
        var psi = new ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in new[] { "--worker", mode, file, sync ? "1" : "0", png ?? "", maxWidth.ToString() }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        bool timedOut = false;
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { timedOut = true; try { p.Kill(true); } catch { } }
        string stdout = "";
        try { stdout = await outTask.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }

        foreach (var line in stdout.Split('\n'))
        {
            var l = line.Trim();
            if (l.StartsWith("@@VALIDATE "))
            {
                using var j = JsonDocument.Parse(l[11..]);
                var o = j.RootElement;
                res.Ok = o.GetProperty("ok").GetBoolean();
                res.Root = o.GetProperty("root").ValueKind == JsonValueKind.String ? o.GetProperty("root").GetString() : null;
                res.Errors = o.GetProperty("errors").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
                res.Ms = o.GetProperty("ms").GetInt64();
            }
            else if (l.StartsWith("@@PREVIEW "))
            {
                using var j = JsonDocument.Parse(l[10..]);
                var o = j.RootElement;
                res.Png = o.GetProperty("png").GetString();
                res.Width = o.GetProperty("width").GetDouble();
                res.Height = o.GetProperty("height").GetDouble();
            }
        }
        if (res.Root == null && res.Errors.Count == 0)
            res.Errors.Add(timedOut ? $"TIMEOUT after {timeoutSec}s while loading" : $"Worker exited {p.ExitCode} without a result");
        else if (timedOut && mode == "preview" && res.Png == null)
            res.Warnings.Add($"Loaded, but rendering timed out after {timeoutSec}s.");
        else if (!timedOut && p.HasExited && p.ExitCode != 0 && res.Root != null)
            res.Warnings.Add($"A control crashed the loader after the load finished (exit {p.ExitCode}); usually a runtime-only control (e.g. ReportWorX viewer). Check that page in GraphWorX.");
        return res;
    }
}
