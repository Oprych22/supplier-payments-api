namespace Payments.Api.Payments;

public sealed class CreatePaymentRequest
{
    public Guid AccountId { get; set; }
    public decimal Amount { get; set; }
    public string SupplierName { get; set; } = "";
    public string SupplierBankRef { get; set; } = "";
    public string? Reference { get; set; }
}

public static class CreatePaymentValidator
{
    /// <summary>Returns an error code, or null when the request is valid.</summary>
    public static string? Validate(CreatePaymentRequest r)
    {
        if (r.AccountId == Guid.Empty) return "validation_failed";
        if (r.Amount <= 0 || decimal.Round(r.Amount, 2) != r.Amount) return "validation_failed";
        if (string.IsNullOrWhiteSpace(r.SupplierName) || r.SupplierName.Length > 200) return "validation_failed";
        if (string.IsNullOrWhiteSpace(r.SupplierBankRef) || r.SupplierBankRef.Length > 64) return "validation_failed";
        if (r.Reference is { Length: > 140 }) return "validation_failed";
        return null;
    }
}
