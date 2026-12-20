using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>No DailySpend row for today, 20 approvals of 10 at once on a limit of 150: 15 released, 5 refused, no 5xx.</summary>
public sealed class C2_FirstOfDay : ICase
{
    public string Id => "C2";
    public bool Holdout => false;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, 150m);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, Enumerable.Repeat(10m, 20).ToList(), ctx.Tokens.Enter(w, w.Alice));
        if (await ctx.Seeder.HasSpendRowAsync(acct))
            return ctx.Finish(Id, false, "setup: a DailySpend row already exists before the first approval");
        var bob = ctx.Tokens.Approve(w, w.Bob);
        var (rs, _) = await ApiClient.BurstAsync(20, i => ctx.Api.ApproveAsync(ids[i], bob));

        var ok = rs.Count(r => r.Status == 200);
        var lim = rs.Count(r => r.Status == 409 && r.Code == "limit_exceeded");
        var fiveXx = rs.Count(r => r.Status is >= 500 or 0);
        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var inv = await Invariant.CheckAsync(acct);
        var pass = ok == 15 && lim == 5 && fiveXx == 0 && spent == 150m && inv.Ok;
        return ctx.Finish(Id, pass, pass ? "" : $"{EvalContext.Summarise(rs)} spent={spent} maxInFlight={ctx.Api.Rec.MaxInFlight} {inv.Reason}".Trim());
    }
}
