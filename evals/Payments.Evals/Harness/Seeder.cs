using Microsoft.EntityFrameworkCore;
using Payments.Api.Auth;
using Payments.Api.Data;

namespace Payments.Evals.Harness;

/// <summary>One company with four users. Alice and Dave can enter, Bob and Carol can approve.</summary>
public sealed record World(Guid CompanyId, Guid Alice, Guid Bob, Guid Carol, Guid Dave);

public sealed class Tokens
{
    public string Create(Guid user, Guid company, IEnumerable<string> roles, TimeSpan? lifetime = null, string? key = null) =>
        TokenFactory.Create(key ?? EvalEnv.SigningKey, user, company, roles, DateTimeOffset.UtcNow + (lifetime ?? TimeSpan.FromMinutes(30)));

    public string Enter(World w, Guid user) => Create(user, w.CompanyId, [Roles.Enter]);
    public string Approve(World w, Guid user) => Create(user, w.CompanyId, [Roles.Approve]);
}

public sealed class Seeder(string timeZoneId)
{
    public string TimeZoneId => timeZoneId;

    public static PaymentsDb NewDb() =>
        new(new DbContextOptionsBuilder<PaymentsDb>().UseSqlServer(EvalEnv.ConnectionString).Options);

    /// <summary>Fresh company and users. Never touches DailySpend.</summary>
    public async Task<World> CreateCompanyAsync(string tag)
    {
        var w = new World(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var db = NewDb();
        db.Companies.Add(new Company { Id = w.CompanyId, Name = $"eval {tag} {w.CompanyId:N}" });
        foreach (var (id, name) in new[] { (w.Alice, "alice"), (w.Bob, "bob"), (w.Carol, "carol"), (w.Dave, "dave") })
            db.Users.Add(new User { Id = id, CompanyId = w.CompanyId, Name = name });
        await db.SaveChangesAsync();
        return w;
    }

    public async Task<Guid> CreateAccountAsync(World w, decimal dailyLimit)
    {
        var id = Guid.NewGuid();
        await using var db = NewDb();
        db.Accounts.Add(new Account { Id = id, CompanyId = w.CompanyId, Name = "eval GBP", Currency = "GBP", DailyLimit = dailyLimit, TimeZoneId = timeZoneId });
        await db.SaveChangesAsync();
        return id;
    }

    public async Task<decimal> SpentTotalAsync(Guid accountId)
    {
        await using var db = NewDb();
        return await db.DailySpend.Where(d => d.AccountId == accountId).SumAsync(d => (decimal?)d.Spent) ?? 0m;
    }

    public async Task<bool> HasSpendRowAsync(Guid accountId)
    {
        await using var db = NewDb();
        return await db.DailySpend.AnyAsync(d => d.AccountId == accountId);
    }

    public async Task<(int Count, decimal Total)> ReleasedAsync(Guid accountId)
    {
        await using var db = NewDb();
        var q = db.Payments.Where(p => p.AccountId == accountId && p.Status == PaymentStatus.Released);
        return (await q.CountAsync(), await q.SumAsync(p => (decimal?)p.Amount) ?? 0m);
    }

    public async Task<int> AwaitingCountAsync(Guid accountId)
    {
        await using var db = NewDb();
        return await db.Payments.CountAsync(p => p.AccountId == accountId && p.Status == PaymentStatus.AwaitingApproval);
    }

    public async Task<Dictionary<Guid, string>> StatusByPaymentAsync(Guid accountId)
    {
        await using var db = NewDb();
        return (await db.Payments.Where(p => p.AccountId == accountId).Select(p => new { p.Id, p.Status }).ToListAsync())
            .ToDictionary(x => x.Id, x => x.Status.ToString());
    }

    /// <summary>Payment ids on the account that have at least one event of the given type.</summary>
    public async Task<HashSet<Guid>> PaymentsWithEventAsync(Guid accountId, string type)
    {
        await using var db = NewDb();
        var ids = await db.PaymentEvents.Where(e => e.Type == type && db.Payments.Any(p => p.Id == e.PaymentId && p.AccountId == accountId))
            .Select(e => e.PaymentId).Distinct().ToListAsync();
        return ids.ToHashSet();
    }

    public async Task<Dictionary<Guid, int>> EventCountsAsync(Guid accountId, string type)
    {
        await using var db = NewDb();
        var ids = await db.PaymentEvents.Where(e => e.Type == type && db.Payments.Any(p => p.Id == e.PaymentId && p.AccountId == accountId))
            .Select(e => e.PaymentId).ToListAsync();
        return ids.GroupBy(i => i).ToDictionary(g => g.Key, g => g.Count());
    }
}
