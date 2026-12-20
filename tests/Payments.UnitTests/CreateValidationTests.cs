using Payments.Api.Payments;

namespace Payments.UnitTests;

public class CreateValidationTests
{
    static CreatePaymentRequest Req(decimal amount = 10.5m, string name = "Supplier", string bank = "GB00BANK", string? reference = null) =>
        new() { AccountId = Guid.NewGuid(), Amount = amount, SupplierName = name, SupplierBankRef = bank, Reference = reference };

    [Theory]
    [InlineData("0")] [InlineData("-1")] [InlineData("10.001")]
    public void Bad_amounts_fail(string amount) =>
        Assert.Equal("validation_failed", CreatePaymentValidator.Validate(Req(amount: decimal.Parse(amount))));

    [Fact] public void Good_amount_passes() => Assert.Null(CreatePaymentValidator.Validate(Req(10.5m)));
    [Fact] public void Empty_supplier_name_fails() => Assert.Equal("validation_failed", CreatePaymentValidator.Validate(Req(name: "")));
    [Fact] public void Empty_bank_ref_fails() => Assert.Equal("validation_failed", CreatePaymentValidator.Validate(Req(bank: " ")));
    [Fact] public void Too_long_fields_fail()
    {
        Assert.Equal("validation_failed", CreatePaymentValidator.Validate(Req(name: new string('a', 201))));
        Assert.Equal("validation_failed", CreatePaymentValidator.Validate(Req(bank: new string('a', 65))));
        Assert.Equal("validation_failed", CreatePaymentValidator.Validate(Req(reference: new string('a', 141))));
    }
}
