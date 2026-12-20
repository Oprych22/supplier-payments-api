using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>An approver from company B approves company A's payment: 404, nothing spent, payment untouched.</summary>
public sealed class C6_CrossCompany : ICase
{
    public string Id => "C6";
    public bool Holdout => false;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var a = await ctx.Seeder.CreateCompanyAsync(Id + "A");
        var b = await ctx.Seeder.CreateCompanyAsync(Id + "B");
        var acct = await ctx.Seeder.CreateAccountAsync(a, 1000m);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, [100m], ctx.Tokens.Enter(a, a.Alice));
        var r = await ctx.Api.ApproveAsync(ids[0], ctx.Tokens.Approve(b, b.Bob));

        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var awaiting = await ctx.Seeder.AwaitingCountAsync(acct);
        var pass = r.Status == 404 && spent == 0m && awaiting == 1;
        return ctx.Finish(Id, pass, pass ? "" : $"status={r.Status} code={r.Code} spent={spent} awaiting={awaiting}");
    }
}
