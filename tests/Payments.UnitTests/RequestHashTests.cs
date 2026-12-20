using Payments.Api.Payments;

namespace Payments.UnitTests;

public class RequestHashTests
{
    static readonly Guid Acc = Guid.NewGuid();
    static CreatePaymentRequest Req(decimal amount = 10m, string? reference = "inv-1") =>
        new() { AccountId = Acc, Amount = amount, SupplierName = "S", SupplierBankRef = "B", Reference = reference };

    [Fact] public void Same_request_same_hash() => Assert.Equal(RequestHash.Compute(Req()), RequestHash.Compute(Req()));
    [Fact] public void Ten_and_ten_point_zero_zero_match() => Assert.Equal(RequestHash.Compute(Req(10m)), RequestHash.Compute(Req(10.00m)));
    [Fact] public void Different_reference_differs() => Assert.NotEqual(RequestHash.Compute(Req()), RequestHash.Compute(Req(reference: "inv-2")));
    [Fact] public void Null_and_empty_reference_match() => Assert.Equal(RequestHash.Compute(Req(reference: null)), RequestHash.Compute(Req(reference: "")));
    [Fact] public void Hash_is_64_hex() => Assert.Matches("^[0-9a-f]{64}$", RequestHash.Compute(Req()));

    [Fact] public void Pipe_in_fields_does_not_collide() => Assert.NotEqual(
        RequestHash.Compute(new() { AccountId = Acc, Amount = 1m, SupplierName = "a|b", SupplierBankRef = "c" }),
        RequestHash.Compute(new() { AccountId = Acc, Amount = 1m, SupplierName = "a", SupplierBankRef = "b|c" }));
}
