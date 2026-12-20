using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>200 concurrent approvals of 10 on a limit of 1000: exactly 100 released, 100 limit_exceeded, nothing else.</summary>
public sealed class C1_Burst : ICase
{
    public string Id => "C1";
    public bool Holdout => false;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, 1000m);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, Enumerable.Repeat(10m, 200).ToList(), ctx.Tokens.Enter(w, w.Alice));
        var bob = ctx.Tokens.Approve(w, w.Bob);
        var (rs, _) = await ApiClient.BurstAsync(200, i => ctx.Api.ApproveAsync(ids[i], bob));

        var ok = rs.Count(r => r.Status == 200);
        var lim = rs.Count(r => r.Status == 409 && r.Code == "limit_exceeded");
        var other = rs.Length - ok - lim;
        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var inv = await Invariant.CheckAsync(acct);
        var pass = ok == 100 && lim == 100 && other == 0 && spent == 1000m && inv.Ok;
        return ctx.Finish(Id, pass, pass ? "" : $"{EvalContext.Summarise(rs)} spent={spent} {inv.Reason}".Trim());
    }
}
