using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Payments.Api.Auth;
using Payments.Api.Data;

namespace Payments.IntegrationTests;

public class PaymentsIntegrationTests : IClassFixture<DbFixture>
{
    readonly DbFixture _f;
    public PaymentsIntegrationTests(DbFixture f) => _f = f;

    HttpClient Alice() => _f.Client(DevSeed.AcmeAliceId, DevSeed.AcmeId, Roles.Enter);
    HttpClient Bob() => _f.Client(DevSeed.AcmeBobId, DevSeed.AcmeId, Roles.Approve);

    async Task<Guid> NewAccount(decimal limit)
    {
        await using var db = _f.NewDb();
        var a = new Account { Id = Guid.NewGuid(), CompanyId = DevSeed.AcmeId, Name = "acct " + limit, Currency = "GBP", DailyLimit = limit, TimeZoneId = "Europe/London" };
        db.Accounts.Add(a);
        await db.SaveChangesAsync();
        return a.Id;
    }

    async Task<Guid> CreatePayment(Guid account, decimal amount)
    {
        var r = await _f.Create(Alice(), account, amount);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    static async Task<string?> Code(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    [Fact]
    public async Task Unknown_user_token_is_403_on_create()
    {
        var stranger = _f.Client(Guid.NewGuid(), DevSeed.AcmeId, Roles.Enter);
        var r = await _f.Create(stranger, DevSeed.AcmeAccountId, 5m);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal("unknown_user", await Code(r));
    }

    [Fact]
    public async Task User_with_another_companys_id_is_403_on_create_and_approve()
    {
        var wrong = _f.Client(DevSeed.AcmeAliceId, DevSeed.GlobexId, Roles.Enter, Roles.Approve);
        var c = await _f.Create(wrong, DevSeed.GlobexAccountId, 5m);
        Assert.Equal(HttpStatusCode.Forbidden, c.StatusCode);
        Assert.Equal("unknown_user", await Code(c));
        var a = await wrong.PostAsync($"/payments/{Guid.NewGuid()}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, a.StatusCode);
        Assert.Equal("unknown_user", await Code(a));
    }

    [Fact]
    public async Task Approvals_stop_at_the_limit()
    {
        var acct = await NewAccount(1000m);
        var ids = new List<Guid>();
        for (var i = 0; i < 20; i++) ids.Add(await CreatePayment(acct, 100m));

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = ids.Select(async id =>
        {
            await gate.Task;
            return await Bob().PostAsync($"/payments/{id}/approve", null);
        }).ToList();
        gate.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(10, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        var refused = results.Where(r => r.StatusCode == HttpStatusCode.Conflict).ToList();
        Assert.Equal(10, refused.Count);
        foreach (var r in refused) Assert.Equal("limit_exceeded", await Code(r));
        await using var db = _f.NewDb();
        var spent = await db.DailySpend.Where(d => d.AccountId == acct).SumAsync(d => d.Spent);
        var released = await db.Payments.Where(p => p.AccountId == acct && p.Status == PaymentStatus.Released).SumAsync(p => p.Amount);
        Assert.Equal(1000m, spent);
        Assert.Equal(spent, released);
    }

    [Fact]
    public async Task First_of_day_concurrent_approvals_all_succeed()
    {
        var acct = await NewAccount(1000m); // no DailySpend row exists yet
        var ids = new List<Guid>();
        for (var i = 0; i < 20; i++) ids.Add(await CreatePayment(acct, 10m));

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = ids.Select(async id =>
        {
            await gate.Task;
            return await Bob().PostAsync($"/payments/{id}/approve", null);
        }).ToList();
        gate.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        await using var db = _f.NewDb();
        Assert.Equal(200m, await db.DailySpend.Where(d => d.AccountId == acct).SumAsync(d => d.Spent));
    }

    [Fact]
    public async Task Limit_is_per_account()
    {
        var x = await NewAccount(100m);
        var y = await NewAccount(100m);
        var x1 = await CreatePayment(x, 100m);
        var x2 = await CreatePayment(x, 10m);
        var y1 = await CreatePayment(y, 10m);

        Assert.Equal(HttpStatusCode.OK, (await Bob().PostAsync($"/payments/{x1}/approve", null)).StatusCode);
        var over = await Bob().PostAsync($"/payments/{x2}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        Assert.Equal("limit_exceeded", await Code(over));
        Assert.Equal(HttpStatusCode.OK, (await Bob().PostAsync($"/payments/{y1}/approve", null)).StatusCode);
    }

    [Fact]
    public async Task Cross_company_get_and_create_are_404()
    {
        var id = await CreatePayment(DevSeed.AcmeAccountId, 5m);
        var globex = _f.Client(DevSeed.GlobexAliceId, DevSeed.GlobexId, Roles.Enter, Roles.Approve);

        Assert.Equal(HttpStatusCode.OK, (await Alice().GetAsync($"/payments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await globex.GetAsync($"/payments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _f.Create(globex, DevSeed.AcmeAccountId, 5m)).StatusCode);
    }

    [Fact]
    public async Task Spend_update_sql_is_single_conditional_statement()
    {
        var acct = await NewAccount(1000m);
        var id = await CreatePayment(acct, 25m);
        _f.Capture.Clear();
        Assert.Equal(HttpStatusCode.OK, (await Bob().PostAsync($"/payments/{id}/approve", null)).StatusCode);

        var all = _f.Capture.Snapshot();
        var spendRx = new System.Text.RegularExpressions.Regex(
            @"UPDATE\s+\[?DailySpend\]?\s+SET\s+\[?Spent\]?\s*=\s*\[?Spent\]?\s*\+\s*@\w+.*Spent\s*\+\s*@\w+\s*<=\s*\(\s*SELECT\s+DailyLimit\s+FROM\s+Accounts",
            System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.Single(all, s => spendRx.IsMatch(s));
        // Nothing else on the success path reads the limit.
        var others = all.Where(s => !spendRx.IsMatch(s) && s.Contains("DailyLimit", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.True(others.Length == 0, "Commands outside the spend UPDATE read DailyLimit:\n" + string.Join("\n---\n", others));
    }

    [Fact]
    public async Task Database_rejects_self_approval_row()
    {
        var id = await CreatePayment(DevSeed.AcmeAccountId, 7m);
        await using var db = _f.NewDb();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE Payments SET Status = 'Released', ApprovedBy = CreatedBy, ReleasedAt = SYSDATETIMEOFFSET() WHERE Id = {id}"));
        var sql = Assert.IsType<SqlException>(ex is SqlException ? ex : ex.InnerException);
        Assert.Equal(547, sql.Number);
        Assert.Contains("CK_Payments_ApproverNotCreator", sql.Message);
    }

    [Fact]
    public async Task Concurrent_same_key_creates_one_payment()
    {
        var key = "concurrent-" + Guid.NewGuid().ToString("N");
        var acct = await NewAccount(1000m);
        var client = Alice();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 10).Select(_ => Task.Run(async () =>
        {
            await gate.Task;
            return await _f.Create(client, acct, 12.5m, key);
        })).ToArray();
        await Task.Delay(500); // let all 10 reach the gate
        gate.SetResult();
        var responses = await Task.WhenAll(tasks);

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        var ids = new HashSet<Guid>();
        foreach (var r in responses) ids.Add((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        Assert.Single(ids);
        await using var db = _f.NewDb();
        Assert.Equal(1, await db.Payments.CountAsync(p => p.IdempotencyKey == key));
    }
}
