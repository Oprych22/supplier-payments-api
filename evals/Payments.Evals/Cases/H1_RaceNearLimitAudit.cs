using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>Limit 100, 10 payments of 30 (3 fit), two approvers per payment, 20 approvals at once.
/// Exactly 3 Released, spent 90, and no Released payment has an ApprovalRefused event (claim-first guarantee).</summary>
public sealed class H1_RaceNearLimitAudit : ICase
{
    public string Id => "H1";
    public bool Holdout => false;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, 100m);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, Enumerable.Repeat(30m, 10).ToList(), ctx.Tokens.Enter(w, w.Alice));
        var bob = ctx.Tokens.Approve(w, w.Bob);
        var carol = ctx.Tokens.Approve(w, w.Carol);
        var (rs, _) = await ApiClient.BurstAsync(20, i => ctx.Api.ApproveAsync(ids[i / 2], i % 2 == 0 ? bob : carol));

        var status = await ctx.Seeder.StatusByPaymentAsync(acct);
        var released = status.Where(kv => kv.Value == "Released").Select(kv => kv.Key).ToList();
        var badStatus = status.Count(kv => kv.Value is not ("Released" or "AwaitingApproval"));
        var refusedEvents = await ctx.Seeder.PaymentsWithEventAsync(acct, "ApprovalRefused");
        var releasedWithRefusal = released.Count(refusedEvents.Contains);
        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var ok200 = rs.Count(r => r.Status == 200);
        var already = rs.Count(r => r.Status == 409 && r.Code == "already_released");
        var limit = rs.Count(r => r.Status == 409 && r.Code == "limit_exceeded");
        var otherCalls = rs.Length - ok200 - already - limit;
        var releasedEvents = await ctx.Seeder.EventCountsAsync(acct, "Released");
        var badReleasedEvents = released.Count(id => releasedEvents.GetValueOrDefault(id) != 1) + releasedEvents.Keys.Count(id => !released.Contains(id));
        var inv = await Invariant.CheckAsync(acct);
        var pass = released.Count == 3 && spent == 90m && badStatus == 0 && releasedWithRefusal == 0 && ok200 == 3 && otherCalls == 0 && badReleasedEvents == 0 && inv.Ok;
        return ctx.Finish(Id, pass, pass ? "" :
            $"{EvalContext.Summarise(rs)} released={released.Count} spent={spent} badStatus={badStatus} releasedWithRefusalEvent={releasedWithRefusal} 200={ok200} already_released={already} limit_exceeded={limit} other={otherCalls} badReleasedEvents={badReleasedEvents} {inv.Reason}".Trim());
    }
}
