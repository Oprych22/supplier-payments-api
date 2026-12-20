using Payments.Api.Payments;
namespace Payments.UnitTests;
public class LocalDayTests
{
    [Theory]
    [InlineData("2026-11-01T04:30:00Z", "America/New_York", "2026-11-01")]
    [InlineData("2026-11-02T04:59:00Z", "America/New_York", "2026-11-01")]
    [InlineData("2026-11-02T05:00:00Z", "America/New_York", "2026-11-02")]
    // UK clocks go back 2026-10-25 01:00Z: 23:30Z on the 24th is BST (already the 25th), 23:30Z on the 25th is GMT (still the 25th).
    [InlineData("2026-10-24T23:30:00Z", "Europe/London", "2026-10-25")]
    [InlineData("2026-10-25T23:30:00Z", "Europe/London", "2026-10-25")]
    [InlineData("2026-11-21T18:29:00Z", "Asia/Kolkata", "2026-11-21")]
    [InlineData("2026-11-21T18:30:00Z", "Asia/Kolkata", "2026-11-22")]
    public void Computes_account_local_day(string utc, string zone, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), LocalDay.For(DateTimeOffset.Parse(utc), zone));
}
