using Payments.Api.Data;

namespace Payments.Api.Payments;

public sealed record PaymentDto(
    Guid Id, Guid AccountId, decimal Amount, string Currency, string SupplierName, string SupplierBankRef,
    string? Reference, string Status, Guid CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy,
    DateTimeOffset? ReleasedAt, DateOnly? ReleasedLocalDay)
{
    public static PaymentDto From(Payment p) => new(
        p.Id, p.AccountId, Money.Of(p.Amount), p.Currency, p.SupplierName, p.SupplierBankRef,
        p.Reference.Length == 0 ? null : p.Reference, p.Status.ToString(), p.CreatedBy, p.CreatedAt,
        p.ApprovedBy, p.ReleasedAt, p.ReleasedLocalDay);
}
