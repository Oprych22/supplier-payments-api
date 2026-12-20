using Microsoft.EntityFrameworkCore;
using Payments.Api.Data;

namespace Payments.Evals.Harness;

public static class Invariant
{
    /// <summary>For each day: DailySpend.Spent == sum of Released amounts that day, and Spent &lt;= limit. Retries DB connection for up to 30 s.</summary>
    public static async Task<(bool Ok, string Reason)> CheckAsync(Guid accountId)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return await CheckOnceAsync(accountId); }
            catch (Exception e) when (attempt < 15 && (e is Microsoft.Data.SqlClient.SqlException or InvalidOperationException))
            {
                await Task.Delay(2000);
            }
        }
    }

    static async Task<(bool, string)> CheckOnceAsync(Guid accountId)
    {
        await using var db = Seeder.NewDb();
        var limit = await db.Accounts.Where(a => a.Id == accountId).Select(a => a.DailyLimit).SingleAsync();
        var spend = await db.DailySpend.Where(d => d.AccountId == accountId).ToListAsync();
        var released = (await db.Payments
            .Where(p => p.AccountId == accountId && p.Status == PaymentStatus.Released)
            .Select(p => new { Day = p.ReleasedLocalDay ?? default, p.Amount }).ToListAsync())
            .GroupBy(p => p.Day).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        foreach (var s in spend)
        {
            var sum = released.GetValueOrDefault(s.LocalDay);
            if (s.Spent != sum) return (false, $"invariant: Spent {s.Spent} != released sum {sum} on {s.LocalDay}");
            if (s.Spent > limit) return (false, $"invariant: Spent {s.Spent} > limit {limit}");
        }
        foreach (var (day, sum) in released)
            if (sum != 0 && spend.All(s => s.LocalDay != day))
                return (false, $"invariant: released {sum} on {day} but no DailySpend row");
        return (true, "");
    }
}
