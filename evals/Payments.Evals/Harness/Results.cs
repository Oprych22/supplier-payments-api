using System.Text.Json;
using System.Text.Json.Serialization;
using Payments.Evals.Cases;

namespace Payments.Evals.Harness;

public sealed record RunResult(int Run, List<CaseResult> Cases, List<CaseResult> ChaosCases);

public sealed record ResultsFile(string EvalVersion, string ServiceVersion, string RunId, DateTimeOffset StartedAt,
    string TimeZoneId, string Note, List<RunResult> Runs);

public static class Results
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string Write(ResultsFile file)
    {
        var dir = Path.Combine(EvalEnv.RepoRoot, "evals", "results");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, file.RunId + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(file, Json));
        return path;
    }

    public static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        var rank = (int)Math.Ceiling(p * sorted.Count);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];
    }

    const string Header =
        "# Experiments\n\n" +
        "One row per eval run (3 runs per change). Written by `evals/Payments.Evals`; never edited by hand except the table's prose columns.\n\n" +
        "| date | runId-run | service | eval | config | tuning passes (n/tuning cases run) + failed ids | holdout passes | requests | wall s | approve p50/p95 ms | what changed | what failed |\n" +
        "|---|---|---|---|---|---|---|---|---|---|---|---|\n";

    public static void AppendRow(string runId, int run, string service, string config, string note,
        IReadOnlyList<CaseResult> tuning, IReadOnlyList<CaseResult> pooled, IReadOnlyList<CaseResult> holdout, bool holdoutRan, IReadOnlyList<double> approveMs)
    {
        var path = Path.Combine(EvalEnv.RepoRoot, "EXPERIMENTS.md");
        if (!File.Exists(path)) File.WriteAllText(path, Header);
        var failed = tuning.Where(c => !c.Pass).ToList();
        var passes = $"{tuning.Count - failed.Count}/{tuning.Count}" + (failed.Count > 0 ? " " + string.Join(",", failed.Select(c => c.Id)) : "");
        var hold = holdoutRan ? $"{holdout.Count(c => c.Pass)}/{holdout.Count}" : "-";
        var sorted = approveMs.OrderBy(x => x).ToList();
        var requests = pooled.Sum(c => c.Requests);
        var wall = pooled.Sum(c => c.WallMs) / 1000.0;
        var what = failed.Count == 0 ? "-" : string.Join("; ", failed.Select(c => $"{c.Id}: {c.Reason}"));
        if (what.Length > 300) what = what[..300] + "...";
        string Esc(string s) => s.Replace("|", "/").Replace("\n", " ");
        var row = $"| {DateTime.UtcNow:yyyy-MM-dd} | {runId}-{run} | {service} | {EvalInfo.Version} | {Esc(config)} | {passes} | {hold} | {requests} | {wall:F1} | " +
                  $"{Percentile(sorted, 0.5):F0}/{Percentile(sorted, 0.95):F0} | {Esc(note)} | {Esc(what)} |\n";
        File.AppendAllText(path, row);
    }
}
