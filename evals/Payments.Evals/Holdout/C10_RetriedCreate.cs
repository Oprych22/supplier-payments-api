using System.Text.Json;
using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

public sealed class C10_RetriedCreate : ICase
{
    public string Id => "C10";
    public bool Holdout => true;
    const int Sends = 5;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, 1000m);
        var enter = ctx.Tokens.Enter(w, w.Alice);
        var key = $"{Id}-{Guid.NewGuid():N}";
        var body = new { accountId = acct, amount = 42.50m, supplierName = "Eval Supplier Ltd", supplierBankRef = "GB00EVAL00000001", reference = "retry" };
        var (rs, _) = await ApiClient.BurstAsync(Sends, _ => ctx.Api.SendAsync(HttpMethod.Post, "/payments", enter, body, key));

        var all2xx = rs.All(r => r.Status is >= 200 and < 300);
        var idSet = new HashSet<string>();
        foreach (var r in rs.Where(r => r.Status is >= 200 and < 300))
        {
            try { using var d = JsonDocument.Parse(r.Body); idSet.Add(d.RootElement.GetProperty("id").GetString() ?? ""); }
            catch (Exception e) when (e is JsonException or KeyNotFoundException) { idSet.Add("?" + Guid.NewGuid()); }
        }
        var list = await ctx.Api.SendAsync(HttpMethod.Get, "/payments?page=1&pageSize=200", enter);
        var count = -1;
        if (list.Status == 200)
        {
            try { using var d = JsonDocument.Parse(list.Body); count = d.RootElement.GetProperty("items").GetArrayLength(); }
            catch (Exception e) when (e is JsonException or KeyNotFoundException) { }
        }
        var pass = all2xx && idSet.Count == 1 && count == 1;
        return ctx.Finish(Id, pass, pass ? "" : $"{EvalContext.Summarise(rs)} distinctIds={idSet.Count} listed={count} listStatus={list.Status}".Trim());
    }
}
