using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Payments.Api.Data;

namespace Payments.UnitTests;

public class SchemaTests
{
    [Fact]
    public void Model_has_unique_idempotency_index_and_checks()
    {
        var opts = new DbContextOptionsBuilder<PaymentsDb>().UseSqlServer("Server=none").Options;
        using var db = new PaymentsDb(opts);
        var model = db.GetService<IDesignTimeModel>().Model;
        var payment = model.FindEntityType(typeof(Payment))!;

        var idx = payment.GetIndexes().Single(i => i.IsUnique
            && i.Properties.Select(p => p.Name).SequenceEqual(new[] { "CompanyId", "IdempotencyKey" }));
        Assert.NotNull(idx);

        var names = model.GetEntityTypes()
            .SelectMany(e => e.GetCheckConstraints()).Select(c => c.Name).ToHashSet();
        foreach (var n in new[] { "CK_Payments_Amount", "CK_DailySpend_Spent", "CK_Payments_ApproverNotCreator", "CK_Payments_StatusApproval" })
            Assert.Contains(n, names);
    }
}
