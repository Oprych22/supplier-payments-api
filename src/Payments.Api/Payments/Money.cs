namespace Payments.Api.Payments;

/// <summary>Money leaves the API with exactly 2 decimal places (the database column is decimal(19,4)).</summary>
public static class Money
{
    // Payment amounts are validated to 2 dp on the way in, so the rounding never changes a stored amount.
    // Account daily limits are seed data and are assumed (not checked) to be 2 dp.
    // Adding 0.00m raises the scale of whole numbers (10 -> 10.00).
    public static decimal Of(decimal stored) => decimal.Round(stored, 2, MidpointRounding.ToEven) + 0.00m;
}
