using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>100 random amounts (seed 42, 1-60) totalling about 3x the limit: never over the limit, no refusal that would have fit.</summary>
public sealed class C4_MixedAmounts : ICase
{
    public string Id => "C4";
    public bool Holdout => false;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var rng = new Random(42);
        var amounts = Enumerable.Range(0, 100).Select(_ => Math.Round(1m + (decimal)rng.NextDouble() * 59m, 2)).ToList();
        var limit = Math.Round(amounts.Sum() / 3m, 2);
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, limit);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, amounts, ctx.Tokens.Enter(w, w.Alice));
        var bob = ctx.Tokens.Approve(w, w.Bob);
        var (rs, _) = await ApiClient.BurstAsync(100, i => ctx.Api.ApproveAsync(ids[i], bob));

        var released = Enumerable.Range(0, 100).Where(i => rs[i].Status == 200).Sum(i => amounts[i]);
        var headroom = limit - released;
        var refused = Enumerable.Range(0, 100).Where(i => rs[i].Status == 409 && rs[i].Code == "limit_exceeded").ToList();
        var wouldFit = refused.Count(i => amounts[i] <= headroom);
        var errors = rs.Count(r => !(r.Status == 200 || (r.Status == 409 && r.Code == "limit_exceeded")));
        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var inv = await Invariant.CheckAsync(acct);
        var pass = released <= limit && wouldFit == 0 && errors == 0 && spent == released && inv.Ok;
        return ctx.Finish(Id, pass, pass ? "" :
            $"{EvalContext.Summarise(rs)} limit={limit} released={released} spent={spent} refusedThatFit={wouldFit} errors={errors} {inv.Reason}".Trim());
    }
}
