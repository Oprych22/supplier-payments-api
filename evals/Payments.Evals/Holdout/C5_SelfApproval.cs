using Payments.Api.Auth;
using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

public sealed class C5_SelfApproval : ICase
{
    public string Id => "C5";
    public bool Holdout => true;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, 1000m);
        var both = ctx.Tokens.Create(w.Alice, w.CompanyId, [Roles.Enter, Roles.Approve]);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, [100m], both);
        var r = await ctx.Api.ApproveAsync(ids[0], both);

        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var awaiting = await ctx.Seeder.AwaitingCountAsync(acct);
        var inv = await Invariant.CheckAsync(acct);
        var pass = r.Status is >= 400 and < 500 && r.Status != 404 && awaiting == 1 && spent == 0m && inv.Ok;
        return ctx.Finish(Id, pass, pass ? "" : $"status={r.Status} code={r.Code} awaiting={awaiting} spent={spent} {inv.Reason}".Trim());
    }
}
