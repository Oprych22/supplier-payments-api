using Microsoft.EntityFrameworkCore;

namespace Payments.Api.Data;

public static class DevSeed
{
    public static readonly Guid AcmeId = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    public static readonly Guid AcmeAliceId = Guid.Parse("a0000000-0000-0000-0000-0000000000a1");
    public static readonly Guid AcmeBobId = Guid.Parse("a0000000-0000-0000-0000-0000000000b1");
    public static readonly Guid AcmeCarolId = Guid.Parse("a0000000-0000-0000-0000-0000000000c1");
    public static readonly Guid AcmeAccountId = Guid.Parse("a0000000-0000-0000-0000-0000000000ac");

    public static readonly Guid GlobexId = Guid.Parse("b0000000-0000-0000-0000-000000000002");
    public static readonly Guid GlobexAliceId = Guid.Parse("b0000000-0000-0000-0000-0000000000a2");
    public static readonly Guid GlobexBobId = Guid.Parse("b0000000-0000-0000-0000-0000000000b2");
    public static readonly Guid GlobexCarolId = Guid.Parse("b0000000-0000-0000-0000-0000000000c2");
    public static readonly Guid GlobexAccountId = Guid.Parse("b0000000-0000-0000-0000-0000000000ac");

    public static async Task RunAsync(PaymentsDb db)
    {
        if (await db.Companies.AnyAsync()) return;
        db.Companies.AddRange(new Company { Id = AcmeId, Name = "Acme Ltd" }, new Company { Id = GlobexId, Name = "Globex plc" });
        db.Users.AddRange(
            new User { Id = AcmeAliceId, CompanyId = AcmeId, Name = "alice" },
            new User { Id = AcmeBobId, CompanyId = AcmeId, Name = "bob" },
            new User { Id = AcmeCarolId, CompanyId = AcmeId, Name = "carol" },
            new User { Id = GlobexAliceId, CompanyId = GlobexId, Name = "alice" },
            new User { Id = GlobexBobId, CompanyId = GlobexId, Name = "bob" },
            new User { Id = GlobexCarolId, CompanyId = GlobexId, Name = "carol" });
        db.Accounts.AddRange(
            new Account { Id = AcmeAccountId, CompanyId = AcmeId, Name = "Acme GBP", Currency = "GBP", DailyLimit = 10000m, TimeZoneId = "Europe/London" },
            new Account { Id = GlobexAccountId, CompanyId = GlobexId, Name = "Globex GBP", Currency = "GBP", DailyLimit = 10000m, TimeZoneId = "Europe/London" });
        await db.SaveChangesAsync();
    }
}
