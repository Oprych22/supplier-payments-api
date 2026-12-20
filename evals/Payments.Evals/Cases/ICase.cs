using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

public interface ICase
{
    string Id { get; }
    bool Holdout { get; }
    /// <summary>Chaos cases (docker faults) are reported separately and excluded from pooled latency/requests/wall.</summary>
    bool Chaos => false;
    Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct);
}

public sealed record CaseResult(string Id, bool Pass, string Reason, int Requests,
    IReadOnlyDictionary<string, int> StatusCounts, double P50Ms, double P95Ms, double WallMs, int MaxInFlight);

/// <summary>Built per case by the runner, so Api and its recorder belong to one case.</summary>
public sealed class EvalContext(Seeder seeder, ApiClient api, Tokens tokens)
{
    public Seeder Seeder => seeder;
    public ApiClient Api => api;
    public Tokens Tokens => tokens;

    public CaseResult Finish(string id, bool pass, string reason)
    {
        var rec = api.Rec;
        var sorted = rec.ApproveMs.OrderBy(x => x).ToList();
        return new CaseResult(id, pass, reason, rec.Requests, new Dictionary<string, int>(rec.StatusCounts),
            Results.Percentile(sorted, 0.5), Results.Percentile(sorted, 0.95), rec.WallMs, rec.MaxInFlight);
    }

    /// <summary>Counts of result statuses plus the problem code for 409s, e.g. "200:100 409/limit_exceeded:100".</summary>
    public static string Summarise(IEnumerable<ApiResult> rs) =>
        string.Join(" ", rs.GroupBy(r => r.Status + (r.Code != null && r.Status != 200 ? "/" + r.Code : ""))
            .OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}"));
}
