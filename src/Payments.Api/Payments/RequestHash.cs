using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Payments.Api.Payments;

public static class RequestHash
{
    public static string Compute(CreatePaymentRequest r)
    {
        // A JSON array keeps field boundaries unambiguous whatever characters the fields contain.
        var canonical = System.Text.Json.JsonSerializer.Serialize(new[]
        {
            r.AccountId.ToString("D"), r.Amount.ToString("F2", CultureInfo.InvariantCulture),
            r.SupplierName, r.SupplierBankRef, r.Reference ?? "",
        });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
