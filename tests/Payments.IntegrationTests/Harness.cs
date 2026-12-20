using System.Data.Common;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Payments.Api.Auth;
using Payments.Api.Data;
using Testcontainers.MsSql;

namespace Payments.IntegrationTests;

/// <summary>
/// The SQL Server the tests run against: IT_DB if set (e.g. the compose database), otherwise one Testcontainers
/// SQL Server started once per test run (same image as compose). It is not disposed here: Testcontainers' reaper
/// (Ryuk) removes it when the run ends. Needs Docker.
/// </summary>
public static class TestSqlServer
{
    static readonly Lazy<Task<string>> Master = new(StartAsync);
    public static Task<string> MasterConnectionAsync() => Master.Value;

    static async Task<string> StartAsync()
    {
        var fromEnv = Environment.GetEnvironmentVariable("IT_DB");
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;
        var container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        return container.GetConnectionString();
    }
}

public static class Harness
{
    public static readonly string JwtKey = Convert.ToBase64String(Enumerable.Range(100, 32).Select(i => (byte)i).ToArray());

    public static string Token(Guid user, Guid company, params string[] roles) =>
        TokenFactory.Create(JwtKey, user, company, roles, DateTimeOffset.UtcNow.AddMinutes(10));
}

public sealed class SqlCapture : DbCommandInterceptor
{
    public readonly List<string> Commands = new();
    void Add(DbCommand c) { lock (Commands) Commands.Add(c.CommandText); }
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand c, CommandEventData e, InterceptionResult<DbDataReader> r) { Add(c); return r; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand c, CommandEventData e, InterceptionResult<DbDataReader> r, CancellationToken ct = default) { Add(c); return new(r); }
    public override InterceptionResult<object> ScalarExecuting(DbCommand c, CommandEventData e, InterceptionResult<object> r) { Add(c); return r; }
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand c, CommandEventData e, InterceptionResult<object> r, CancellationToken ct = default) { Add(c); return new(r); }
    public override InterceptionResult<int> NonQueryExecuting(DbCommand c, CommandEventData e, InterceptionResult<int> r) { Add(c); return r; }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand c, CommandEventData e, InterceptionResult<int> r, CancellationToken ct = default) { Add(c); return new(r); }
    public string[] Snapshot() { lock (Commands) return Commands.ToArray(); }
    public void Clear() { lock (Commands) Commands.Clear(); }
}

/// <summary>One fresh database PaymentsIt_xxxx per fixture (= per test class), migrated via EF, dropped on dispose.</summary>
public sealed class DbFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public readonly SqlCapture Capture = new();
    readonly string _dbName = "PaymentsIt_" + Guid.NewGuid().ToString("N")[..12];
    public string ConnectionString { get; private set; } = "";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var cs = ConnectionString;
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Payments", cs);
        builder.UseSetting("Jwt:SigningKey", Harness.JwtKey);
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<DbContextOptions<PaymentsDb>>();
            s.AddDbContext<PaymentsDb>((sp, o) => o.UseSqlServer(cs).AddInterceptors(Capture));
        });
    }

    public PaymentsDb NewDb() => new(new DbContextOptionsBuilder<PaymentsDb>().UseSqlServer(ConnectionString).Options);

    public async Task InitializeAsync()
    {
        var b = new SqlConnectionStringBuilder(await TestSqlServer.MasterConnectionAsync()) { InitialCatalog = _dbName };
        ConnectionString = b.ConnectionString;
        try
        {
            await using var db = NewDb();
            await db.Database.MigrateAsync();
            await DevSeed.RunAsync(db);
        }
        catch
        {
            await DropDatabase();
            throw;
        }
    }

    async Task DropDatabase()
    {
        SqlConnection.ClearAllPools();
        await using var db = NewDb();
        await db.Database.EnsureDeletedAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await DropDatabase();
    }

    public HttpClient Client(Guid user, Guid company, params string[] roles)
    {
        var c = CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Harness.Token(user, company, roles));
        return c;
    }

    public async Task<HttpResponseMessage> Create(HttpClient c, Guid account, decimal amount, string? key = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/payments")
        {
            Content = JsonContent.Create(new { accountId = account, amount, supplierName = "Supplier", supplierBankRef = "GB00BANK0001", reference = "r" })
        };
        req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString("N"));
        return await c.SendAsync(req);
    }
}
