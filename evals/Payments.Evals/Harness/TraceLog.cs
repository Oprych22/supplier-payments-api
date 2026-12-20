using System.Text.Json;

namespace Payments.Evals.Harness;

/// <summary>One JSON line per HTTP call: method, path, status, ms, case id. No tokens, no bodies.</summary>
public sealed class TraceLog : IDisposable
{
    readonly StreamWriter _w;
    readonly object _lock = new();

    public static TraceLog Create(string runId) => new(runId);
    TraceLog(string runId)
    {
        var dir = Path.Combine(EvalEnv.RepoRoot, "evals", "traces");
        Directory.CreateDirectory(dir);
        _w = new StreamWriter(Path.Combine(dir, runId + ".jsonl"), append: true) { AutoFlush = true };
    }

    public void Add(int run, string caseId, string method, string path, int status, double ms, string? instance = null)
    {
        var line = JsonSerializer.Serialize(new { run, caseId, method, path, status, ms = Math.Round(ms, 1), instance });
        lock (_lock) _w.WriteLine(line);
    }

    public void Dispose() => _w.Dispose();
}
