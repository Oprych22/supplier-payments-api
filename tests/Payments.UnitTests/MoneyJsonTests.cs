using System.Text.Json;
using Payments.Api.Data;
using Payments.Api.Payments;

namespace Payments.UnitTests;

/// <summary>The database stores decimal(19,4); the API shows money with exactly 2 decimal places.</summary>
public class MoneyJsonTests
{
    static string AmountJson(decimal stored)
    {
        var p = new Payment { Id = Guid.NewGuid(), AccountId = Guid.NewGuid(), Amount = stored, Status = PaymentStatus.Released };
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(PaymentDto.From(p)));
        return doc.RootElement.GetProperty("Amount").GetRawText();
    }

    [Fact] public void Amount_read_back_at_scale_4_shows_2_places() => Assert.Equal("125.50", AmountJson(125.5000m));
    [Fact] public void Whole_amount_shows_2_places() => Assert.Equal("10.00", AmountJson(10m));
    [Fact] public void Money_helper_keeps_value() => Assert.Equal(9876.55m, Money.Of(9876.5500m));
}
