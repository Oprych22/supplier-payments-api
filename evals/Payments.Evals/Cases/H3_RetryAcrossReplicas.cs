using System.Text.Json;
using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>20 payments of 10 (limit 1000). Approver X sends 3 concurrent approvals per payment in one gated burst, then 2 more repeats; calls must hit at least 2 instances.
/// Every call must be 200 with the same payment id and status Released; spent 200 once per payment; a different approver then gets 409 already_released.</summary>
public sealed class H3_RetryAcrossReplicas : ICase
{
    public string Id => "H3";
    public bool Holdout => false;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, 1000m);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, Enumerable.Repeat(10m, 20).ToList(), ctx.Tokens.Enter(w, w.Alice));
        var x = ctx.Tokens.Approve(w, w.Bob);
        var y = ctx.Tokens.Approve(w, w.Carol);

        // Phase 1: 3 concurrent approvals per payment by X in one gated burst (races first claims across replicas).
        var (firsts, _) = await ApiClient.BurstAsync(60, i => ctx.Api.ApproveAsync(ids[i / 3], x));
        // Phase 2: 2 more repeats per payment.
        var (repeats, _) = await ApiClient.BurstAsync(40, i => ctx.Api.ApproveAsync(ids[i / 2], x));
        var all = firsts.Concat(repeats).ToList();

        var bad = new List<string>();
        for (var i = 0; i < all.Count; i++)
        {
            var expected = ids[i < 60 ? i / 3 : (i - 60) / 2];
            var r = all[i];
            if (r.Status != 200) { bad.Add($"call{i}={r.Status}/{r.Code}"); continue; }
            try
            {
                using var doc = JsonDocument.Parse(r.Body);
                var id = doc.RootElement.GetProperty("id").GetGuid();
                var st = doc.RootElement.GetProperty("status").GetString();
                if (id != expected || st != "Released") bad.Add($"call{i}=id/status {id == expected}/{st}");
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException) { bad.Add($"call{i}=unparsable body"); }
        }
        var other = await ctx.Api.ApproveAsync(ids[0], y);
        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var inv = await Invariant.CheckAsync(acct);
        var instanceSet = all.Select(r => r.Instance).Where(s => s != null).Distinct().ToList();
        var instances = string.Join(",", instanceSet);
        var instanceMsg = instanceSet.Count == 0 ? "instance header missing" : instanceSet.Count < 2 ? $"only one instance seen ({instances})" : "";
        var pass = instanceMsg == "" && bad.Count == 0 && other is { Status: 409, Code: "already_released" } && spent == 200m && inv.Ok;
        return ctx.Finish(Id, pass, pass ? "" :
            $"{instanceMsg} nonOk={bad.Count} [{string.Join(" ", bad.Take(6))}] otherApprover={other.Status}/{other.Code} spent={spent} instances={instances} {inv.Reason}".Trim());
    }
}
