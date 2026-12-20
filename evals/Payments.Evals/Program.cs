using System.Reflection;
using System.Text.Json;
using Payments.Evals.Cases;
using Payments.Evals.Harness;

namespace Payments.Evals;

public static class EvalMain
{
    // IANA zones spread around the clock so one of them is always near local midday.
    static readonly string[] Zones =
    [
        "Pacific/Auckland", "Australia/Sydney", "Asia/Tokyo", "Asia/Singapore", "Asia/Kolkata", "Asia/Dubai",
        "Europe/Moscow", "Europe/Athens", "Europe/Berlin", "Europe/London", "Atlantic/Azores", "America/Sao_Paulo",
        "America/New_York", "America/Chicago", "America/Denver", "America/Los_Angeles", "America/Anchorage", "Pacific/Honolulu",
    ];

    public static async Task<int> Main(string[] args)
    {
        int runs = 3; string? only = null; var holdout = false; var note = ""; var config = "default";
        for (var i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--runs": runs = int.Parse(args[++i]); break;
                case "--cases": only = args[++i]; break;
                case "--holdout": holdout = true; break;
                case "--note": note = args[++i]; break;
                case "--config": config = args[++i]; break;
                default: Console.Error.WriteLine($"unknown argument {args[i]}"); return 2;
            }

        var tz = PickZone(DateTimeOffset.UtcNow);
        var wanted = only?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cases = Assembly.GetExecutingAssembly().GetTypes()
            .Where(t => !t.IsAbstract && typeof(ICase).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null)
            .Select(t => (ICase)Activator.CreateInstance(t)!)
            .Where(c => (holdout || !c.Holdout) && (wanted == null || wanted.Contains(c.Id)))
            .OrderBy(c => c.Holdout).ThenBy(c => int.Parse(new string(c.Id.Where(char.IsDigit).ToArray())))
            .ToList();
        if (cases.Count == 0) { Console.Error.WriteLine("no cases selected"); return 2; }

        var runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        using var trace = TraceLog.Create(runId);
        using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 2000 }) { Timeout = TimeSpan.FromSeconds(40) };
        var service = await ServiceVersionAsync(http);
        var seeder = new Seeder(tz);
        var tokens = new Tokens();
        Console.WriteLine($"runId={runId} service={service} eval={EvalInfo.Version} timeZone={tz} cases={string.Join(",", cases.Select(c => c.Id))}");

        var file = new ResultsFile(EvalInfo.Version, service, runId, DateTimeOffset.UtcNow, tz, note, []);
        var failures = 0;
        for (var run = 1; run <= runs; run++)
        {
            var results = new List<CaseResult>();
            var approveMs = new List<double>();
            var chaosResults = new List<CaseResult>();
            var tuning = new List<CaseResult>(); var pooled = new List<CaseResult>(); var hold = new List<CaseResult>();
            foreach (var c in cases)
            {
                var rec = new CaseRecorder();
                var ctx = new EvalContext(seeder, new ApiClient(http, trace, rec, c.Id, run), tokens);
                CaseResult r;
                try { r = await c.RunAsync(ctx, CancellationToken.None); }
                catch (Exception e)
                {
                    r = ctx.Finish(c.Id, false, $"runner error: {e.GetType().Name}: {e.Message}");
                }
                if (c.Holdout)
                {
                    r = new CaseResult(r.Id, r.Pass, "", 0, new Dictionary<string, int>(), 0, 0, 0, 0);
                    Console.WriteLine($"run {run} {r.Id} {(r.Pass ? "pass" : "fail")}");
                    hold.Add(r);
                }
                else
                {
                    Console.WriteLine($"run {run} {r.Id} {(r.Pass ? "pass" : "FAIL")} req={r.Requests} p50={r.P50Ms:F0} p95={r.P95Ms:F0} wall={r.WallMs:F0}ms inflight={r.MaxInFlight} {r.Reason}");
                    tuning.Add(r);
                    if (!r.Pass) failures++;
                    if (PoolIds.Contains(c.Id)) { pooled.Add(r); approveMs.AddRange(rec.ApproveMs); }
                }
                if (c.Chaos) chaosResults.Add(r); else results.Add(r);
            }
            file.Runs.Add(new RunResult(run, results, chaosResults));
            Results.AppendRow(runId, run, service, config, note, tuning, pooled, hold, holdout, approveMs);
            Results.Write(file);
        }
        Console.WriteLine("wrote " + Results.Write(file));
        return failures == 0 ? 0 : 1;
    }

    static readonly HashSet<string> PoolIds = ["C1", "C2", "C4", "C7", "H1", "H3"];

    static string PickZone(DateTimeOffset utcNow)
    {
        string? best = null; var bestDist = double.MaxValue;
        foreach (var id in Zones)
        {
            TimeZoneInfo z;
            try { z = TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { continue; }
            var local = TimeZoneInfo.ConvertTime(utcNow, z).TimeOfDay.TotalHours;
            if (local < 10 || local > 14) continue;
            var d = Math.Abs(local - 12);
            if (d < bestDist) { best = id; bestDist = d; }
        }
        return best ?? throw new InvalidOperationException("no listed zone is between 10:00 and 14:00 local");
    }

    static async Task<string> ServiceVersionAsync(HttpClient http)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(EvalEnv.BaseUrl + "/health/live"));
            return doc.RootElement.GetProperty("version").GetString() ?? "unknown";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return "unreachable"; }
    }
}
