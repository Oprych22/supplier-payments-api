using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>300 approvals of 10 on a limit of 2000, paced (one every 20 ms) so load continues after one API replica is killed
/// on the 100th response. 502s are counted, not failures. Every approval that is not 200/409 is retried once.
/// Pass: at least one response before the kill came from the killed instance (X-Service-Instance), invariant holds, released = 200, nothing unsettled.</summary>
public sealed class C14_ReplicaKilled : ICase
{
    public string Id => "C14";
    public bool Holdout => false;
    public bool Chaos => true;

    public Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct) =>
        Harness.Chaos.WithRestoreAsync(ctx, Id, restartNginx: true, async () =>
        {
            var w = await ctx.Seeder.CreateCompanyAsync(Id);
            var acct = await ctx.Seeder.CreateAccountAsync(w, 2000m);
            var ids = await ctx.Api.CreatePaymentsAsync(acct, Enumerable.Repeat(10m, 300).ToList(), ctx.Tokens.Enter(w, w.Alice));
            var bob = ctx.Tokens.Approve(w, w.Bob);
            var killed = "none"; long killTicks = 0;
            var (first, hook) = await Paced.RunAsync(300, 20, i => ctx.Api.ApproveAsync(ids[i], bob), 100,
                async () =>
                {
                    killed = await Harness.Chaos.PickApiAsync();
                    killTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                    await Harness.Chaos.KillAsync(killed);
                });
            if (hook != null) await hook;

            var observed = first.Count(r => !r.Settled);
            var final = (ApiResult[])first.Clone();
            var failed = Enumerable.Range(0, 300).Where(i => !first[i].Settled).ToList();
            var retried = await Task.WhenAll(failed.Select(i => ctx.Api.ApproveAsync(ids[i], bob)));
            for (var k = 0; k < failed.Count; k++) final[failed[k]] = retried[k];

            var unsettled = final.Count(r => !r.Settled);
            var (relCount, _) = await ctx.Seeder.ReleasedAsync(acct);
            var spent = await ctx.Seeder.SpentTotalAsync(acct);
            var inv = await Invariant.CheckAsync(acct);
            var servedByKilled = killTicks == 0 ? 0 : first.Count(r => r.Instance == killed && r.EndTicks < killTicks);
            var stalls = first.Count(r => r.Status == 0 || r.Ms > 4000);
            var info = $"first[{EvalContext.Summarise(first)}] clientFaults={observed} stalls={stalls} servedByKilledBeforeKill={servedByKilled} retried={failed.Count} unsettled={unsettled} released={relCount} spent={spent} killed={killed}";
            if (servedByKilled == 0) return ctx.Finish(Id, false, "killed replica served no traffic before the kill (inconclusive): " + info);
            var pass = inv.Ok && spent <= 2000m && relCount == 200 && unsettled == 0;
            return ctx.Finish(Id, pass, pass ? info : $"{info} {inv.Reason}".Trim());
        });
}
