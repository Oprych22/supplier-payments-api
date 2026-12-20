using System.Diagnostics;
using Payments.Evals.Cases;

namespace Payments.Evals.Harness;

/// <summary>Shells out to docker / docker compose from the repo root.</summary>
public static class Chaos
{
    public static async Task<(int Exit, string Output)> RunAsync(params string[] args)
    {
        var psi = new ProcessStartInfo(args[0]) { WorkingDirectory = EvalEnv.RepoRoot, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args.Skip(1)) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        return (p.ExitCode, (await outTask + await errTask).Trim());
    }

    /// <summary>Runs the body, then always restores compose. A restore failure is recorded next to the case result, not instead of it.</summary>
    public static async Task<CaseResult> WithRestoreAsync(EvalContext ctx, string id, bool restartNginx, Func<Task<CaseResult>> body)
    {
        CaseResult result;
        try { result = await body(); }
        catch (Exception e) { result = ctx.Finish(id, false, $"runner error: {e.GetType().Name}: {e.Message}"); }
        try { await RestoreAsync(restartNginx); }
        catch (Exception e)
        {
            result = result with { Pass = false, Reason = $"{result.Reason} | RESTORE FAILED: {e.GetType().Name}: {e.Message}".Trim() };
        }
        return result;
    }

    public static async Task<string> PickApiAsync()
    {
        var (_, ids) = await RunAsync("docker", "compose", "ps", "-q", "api");
        var id = ids.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
                 ?? throw new InvalidOperationException("no api container found");
        return id[..12];
    }

    public static async Task KillAsync(string shortId)
    {
        var (exit, o) = await RunAsync("docker", "kill", shortId);
        if (exit != 0) throw new InvalidOperationException("docker kill failed: " + o);
    }

    public static async Task StopDbThenStartAsync(TimeSpan gap)
    {
        await RunAsync("docker", "compose", "stop", "db");
        await Task.Delay(gap);
        await RunAsync("docker", "compose", "start", "db");
    }

    /// <summary>Brings the whole stack back and waits for /health/ready. nginx is restarted so it re-resolves replicas.</summary>
    public static async Task RestoreAsync(bool restartNginx)
    {
        await RunAsync("docker", "compose", "up", "-d");
        await RunAsync("docker", "compose", "start", "db");
        if (restartNginx) await RunAsync("docker", "compose", "restart", "nginx");
        await WaitReadyAsync(TimeSpan.FromSeconds(120));
    }

    public static async Task WaitReadyAsync(TimeSpan timeout)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            try
            {
                var r = await http.GetAsync(EvalEnv.BaseUrl + "/health/ready");
                if (r.IsSuccessStatusCode) return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
            await Task.Delay(1000);
        }
        throw new TimeoutException("/health/ready did not return 200 in time");
    }
}
