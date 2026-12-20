using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

public sealed class C3_ExactFit : ICase
{
    public string Id => "C3";
    public bool Holdout => true;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, 1000m);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, [700m, 300m, 0.01m], ctx.Tokens.Enter(w, w.Alice));
        var bob = ctx.Tokens.Approve(w, w.Bob);
        var r1 = await ctx.Api.ApproveAsync(ids[0], bob);
        var r2 = await ctx.Api.ApproveAsync(ids[1], bob);
        var r3 = await ctx.Api.ApproveAsync(ids[2], bob);

        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var awaiting = await ctx.Seeder.AwaitingCountAsync(acct);
        var inv = await Invariant.CheckAsync(acct);
        var ok12 = r1.Status is >= 200 and < 300 && r2.Status is >= 200 and < 300;
        var refused = r3.Status is < 200 or >= 300;
        var pass = ok12 && refused && awaiting == 1 && spent == 1000m && inv.Ok;
        return ctx.Finish(Id, pass, pass ? "" : $"{r1.Status},{r2.Status},{r3.Status}/{r3.Code} awaiting={awaiting} spent={spent} {inv.Reason}".Trim());
    }
}
