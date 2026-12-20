using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>Two different approvers approve the same payment at once: exactly one 200, one 409 already_released, spent once.
/// Ten payments race behind one gate so a lucky ordering does not hide a bug.</summary>
public sealed class C7_DoubleApproval : ICase
{
    public string Id => "C7";
    public bool Holdout => false;
    const int Pairs = 10;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, 10000m);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, Enumerable.Repeat(25m, Pairs).ToList(), ctx.Tokens.Enter(w, w.Alice));
        var bob = ctx.Tokens.Approve(w, w.Bob);
        var carol = ctx.Tokens.Approve(w, w.Carol);
        var (rs, _) = await ApiClient.BurstAsync(Pairs * 2, i => ctx.Api.ApproveAsync(ids[i / 2], i % 2 == 0 ? bob : carol));

        var badPairs = 0;
        for (var p = 0; p < Pairs; p++)
        {
            var x = rs[p * 2]; var y = rs[p * 2 + 1];
            var one200 = (x.Status == 200) != (y.Status == 200);
            var loser = x.Status == 200 ? y : x;
            if (!(one200 && loser.Status == 409 && loser.Code == "already_released")) badPairs++;
        }
        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var inv = await Invariant.CheckAsync(acct);
        var pass = badPairs == 0 && spent == Pairs * 25m && inv.Ok;
        return ctx.Finish(Id, pass, pass ? "" : $"{EvalContext.Summarise(rs)} badPairs={badPairs} spent={spent} want={Pairs * 25m} {inv.Reason}".Trim());
    }
}
