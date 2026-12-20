using System.Diagnostics;
using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>200 approvals of 10 on a limit of 1000, paced (one every 100 ms, about 20 s) so load keeps arriving while SQL Server is
/// stopped after the 50th response and started 5 s after the stop completes. Failed approvals are retried for up to 60 s.
/// Pass: fault observed (a first-attempt 5xx or status 0), invariant holds, spent &lt;= limit, nothing unsettled, released = 100, zero HTTP 500.</summary>
public sealed class C15_DatabaseRestart : ICase
{
    public string Id => "C15";
    public bool Holdout => false;
    public bool Chaos => true;

    public Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct) =>
        Harness.Chaos.WithRestoreAsync(ctx, Id, restartNginx: false, async () =>
        {
            var w = await ctx.Seeder.CreateCompanyAsync(Id);
            var acct = await ctx.Seeder.CreateAccountAsync(w, 1000m);
            var ids = await ctx.Api.CreatePaymentsAsync(acct, Enumerable.Repeat(10m, 200).ToList(), ctx.Tokens.Enter(w, w.Alice));
            var bob = ctx.Tokens.Approve(w, w.Bob);
            var (first, hook) = await Paced.RunAsync(200, 100, i => ctx.Api.ApproveAsync(ids[i], bob), 50,
                () => Harness.Chaos.StopDbThenStartAsync(TimeSpan.FromSeconds(5)));
            if (hook != null) await hook;

            var final = (ApiResult[])first.Clone();
            var sw = Stopwatch.StartNew();
            var rounds = 0;
            while (sw.Elapsed < TimeSpan.FromSeconds(60))
            {
                var failed = Enumerable.Range(0, 200).Where(i => !final[i].Settled).ToList();
                if (failed.Count == 0) break;
                rounds++;
                var res = await Task.WhenAll(failed.Select(i => ctx.Api.ApproveAsync(ids[i], bob)));
                for (var k = 0; k < failed.Count; k++) final[failed[k]] = res[k];
                if (final.Any(r => !r.Settled)) await Task.Delay(2000, ct);
            }

            var unsettled = final.Count(r => !r.Settled);
            var c500 = first.Count(r => r.Status == 500);
            var c503 = first.Count(r => r.Status == 503);
            var hits = first.Count(r => r.Status is >= 500 or 0);
            await Harness.Chaos.WaitReadyAsync(TimeSpan.FromSeconds(60));
            var (relCount, _) = await ctx.Seeder.ReleasedAsync(acct);
            var spent = await ctx.Seeder.SpentTotalAsync(acct);
            var inv = await Invariant.CheckAsync(acct);
            var info = $"first[{EvalContext.Summarise(first)}] faultHits={hits} 500={c500} 503={c503} retryRounds={rounds} unsettled={unsettled} released={relCount} spent={spent}";
            if (hits == 0) return ctx.Finish(Id, false, "fault not observed (inconclusive): " + info);
            var pass = inv.Ok && spent <= 1000m && unsettled == 0 && relCount == 100 && c500 == 0;
            return ctx.Finish(Id, pass, pass ? info : $"{info} {inv.Reason}".Trim());
        });
}
