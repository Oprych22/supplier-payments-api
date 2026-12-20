#:package Microsoft.Data.SqlClient@6.1.1
#:property PublishAot=false
// Domain exploration before design: checks assumptions A1-A5 against a real SQL Server.
// Run: dotnet run explore/explore.cs -- "<connection string>" [runs]
// Each concurrent worker uses its own pooled connection, which is how several app servers look to the database.
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.SqlClient;

const string Version = "explore-0.1";
var cs = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("EXPLORE_DB")
    ?? throw new ArgumentException("connection string required");
int runs = args.Length > 1 ? int.Parse(args[1]) : 3;

const decimal Limit = 1000m, Amount = 10m;
const int Attempts = 200; // correct answer: exactly 100 succeed, total exactly 1000
var results = new List<object>();

await Exec(cs.Replace("Database=Explore", "Database=master"),
    "IF DB_ID('Explore') IS NULL CREATE DATABASE Explore;");
await Exec(cs, """
    DROP TABLE IF EXISTS Payments; DROP TABLE IF EXISTS DailySpend; DROP TABLE IF EXISTS Accounts;
    CREATE TABLE Accounts (Id int PRIMARY KEY, DailyLimit decimal(19,4) NOT NULL);
    CREATE TABLE Payments (Id bigint IDENTITY PRIMARY KEY, AccountId int NOT NULL, Day date NOT NULL, Amount decimal(19,4) NOT NULL);
    CREATE INDEX IX_Payments_Account_Day ON Payments(AccountId, Day) INCLUDE (Amount);
    CREATE TABLE DailySpend (AccountId int NOT NULL, Day date NOT NULL, Spent decimal(19,4) NOT NULL, PRIMARY KEY (AccountId, Day));
    """);

var day = new DateTime(2026, 11, 21);

for (int run = 1; run <= runs; run++)
{
    results.Add(await Scenario("A1 naive read-sum-insert, READ COMMITTED", run, 1, NaiveReadCommitted));
    results.Add(await Scenario("A2 conditional UPDATE on daily row", run, 1, ConditionalUpdate));
    results.Add(await Scenario("A3 read-sum-insert, SERIALIZABLE", run, 1, NaiveSerializable));
    // A5: same mechanism as A2, 200 approvals spread over 50 accounts instead of one hot row
    results.Add(await Scenario("A5 conditional UPDATE, 50 accounts", run, 50, ConditionalUpdate));
}

results.Add(TimeZones());

var json = JsonSerializer.Serialize(new { version = Version, at = DateTime.UtcNow, results },
    new JsonSerializerOptions { WriteIndented = true });
Directory.CreateDirectory("explore/results");
var outPath = $"explore/results/explore-{DateTime.UtcNow:yyyyMMddTHHmmss}.json";
File.WriteAllText(outPath, json);
Console.WriteLine(json);
Console.WriteLine($"written {outPath}");

// ---------- scenarios ----------

async Task<object> Scenario(string name, int run, int accounts, Func<int, Task<string>> attempt)
{
    await Exec(cs, "DELETE Payments; DELETE DailySpend; DELETE Accounts;");
    for (int a = 1; a <= accounts; a++)
    {
        await Exec(cs, $"INSERT Accounts VALUES ({a}, {Limit});");
        await Exec(cs, $"INSERT DailySpend VALUES ({a}, '{day:yyyy-MM-dd}', 0);");
    }
    var latencies = new double[Attempts];
    var outcomes = new string[Attempts];
    var wall = Stopwatch.StartNew();
    var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var tasks = Enumerable.Range(0, Attempts).Select(i => Task.Run(async () =>
    {
        await gate.Task;
        var sw = Stopwatch.StartNew();
        try { outcomes[i] = await attempt(1 + i % accounts); }
        catch (SqlException e) when (e.Number == 1205) { outcomes[i] = "deadlock"; }
        catch (SqlException e) { outcomes[i] = $"sqlerror {e.Number}"; }
        latencies[i] = sw.Elapsed.TotalMilliseconds;
    })).ToArray();
    gate.SetResult();
    await Task.WhenAll(tasks);
    wall.Stop();

    var perAccount = new List<object>();
    int overspentAccounts = 0;
    for (int a = 1; a <= accounts; a++)
    {
        var paid = (decimal)(await Scalar(cs, $"SELECT ISNULL(SUM(Amount),0) FROM Payments WHERE AccountId={a}"))!;
        if (paid > Limit) overspentAccounts++;
        if (accounts == 1) perAccount.Add(new { account = a, paid, limit = Limit, overspend = Math.Max(0, paid - Limit) });
    }
    var sorted = latencies.OrderBy(x => x).ToArray();
    var counts = outcomes.GroupBy(o => o).ToDictionary(g => g.Key, g => g.Count());
    Console.WriteLine($"run {run} | {name} | {string.Join(", ", counts.Select(kv => $"{kv.Key}={kv.Value}"))} | overspent accounts {overspentAccounts}/{accounts} | wall {wall.ElapsedMilliseconds} ms");
    return new
    {
        scenario = name, run, accounts, attempts = Attempts, outcomes = counts, overspentAccounts, perAccount,
        wallMs = wall.ElapsedMilliseconds, p50Ms = Math.Round(sorted[Attempts / 2], 1),
        p95Ms = Math.Round(sorted[(int)(Attempts * 0.95)], 1), maxMs = Math.Round(sorted[^1], 1),
    };
}

async Task<string> NaiveReadCommitted(int account) => await ReadSumInsert(account, System.Data.IsolationLevel.ReadCommitted);
async Task<string> NaiveSerializable(int account) => await ReadSumInsert(account, System.Data.IsolationLevel.Serializable);

// What a sensible first version looks like: read today's total, check, insert, in one transaction.
async Task<string> ReadSumInsert(int account, System.Data.IsolationLevel iso)
{
    await using var c = new SqlConnection(cs); await c.OpenAsync();
    await using var tx = (SqlTransaction)await c.BeginTransactionAsync(iso);
    var sumCmd = new SqlCommand("SELECT ISNULL(SUM(Amount),0) FROM Payments WHERE AccountId=@a AND Day=@d", c, tx);
    sumCmd.Parameters.AddWithValue("@a", account); sumCmd.Parameters.AddWithValue("@d", day);
    var spent = (decimal)(await sumCmd.ExecuteScalarAsync())!;
    if (spent + Amount > Limit) { await tx.RollbackAsync(); return "refused"; }
    var ins = new SqlCommand("INSERT Payments(AccountId, Day, Amount) VALUES (@a, @d, @m)", c, tx);
    ins.Parameters.AddWithValue("@a", account); ins.Parameters.AddWithValue("@d", day); ins.Parameters.AddWithValue("@m", Amount);
    await ins.ExecuteNonQueryAsync();
    await tx.CommitAsync();
    return "released";
}

// Check and spend in one statement on a per-account-per-day row, then record the payment in the same transaction.
async Task<string> ConditionalUpdate(int account)
{
    await using var c = new SqlConnection(cs); await c.OpenAsync();
    await using var tx = (SqlTransaction)await c.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
    var upd = new SqlCommand("""
        UPDATE DailySpend SET Spent = Spent + @m
        WHERE AccountId=@a AND Day=@d AND Spent + @m <= (SELECT DailyLimit FROM Accounts WHERE Id=@a)
        """, c, tx);
    upd.Parameters.AddWithValue("@a", account); upd.Parameters.AddWithValue("@d", day); upd.Parameters.AddWithValue("@m", Amount);
    if (await upd.ExecuteNonQueryAsync() == 0) { await tx.RollbackAsync(); return "refused"; }
    var ins = new SqlCommand("INSERT Payments(AccountId, Day, Amount) VALUES (@a, @d, @m)", c, tx);
    ins.Parameters.AddWithValue("@a", account); ins.Parameters.AddWithValue("@d", day); ins.Parameters.AddWithValue("@m", Amount);
    await ins.ExecuteNonQueryAsync();
    await tx.CommitAsync();
    return "released";
}

// A4: which local day an instant belongs to, and how long that day is, around DST changes.
object TimeZones()
{
    var checks = new List<object>();
    foreach (var (tzId, localDay) in new[] {
        ("America/New_York", new DateTime(2026, 3, 8)), ("America/New_York", new DateTime(2026, 11, 1)),
        ("Europe/London", new DateTime(2026, 3, 29)), ("Europe/London", new DateTime(2026, 10, 25)),
        ("Asia/Kolkata", new DateTime(2026, 11, 21)), ("Eastern Standard Time", new DateTime(2026, 11, 21)) })
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(tzId);
            var startUtc = TimeZoneInfo.ConvertTimeToUtc(localDay, tz);
            var endUtc = TimeZoneInfo.ConvertTimeToUtc(localDay.AddDays(1), tz);
            // an instant one minute before local midnight, back to local day
            var lastMinute = endUtc.AddMinutes(-1);
            var backToLocal = TimeZoneInfo.ConvertTimeFromUtc(lastMinute, tz);
            checks.Add(new { tzId, localDay = localDay.ToString("yyyy-MM-dd"), startUtc, endUtc,
                hours = (endUtc - startUtc).TotalHours, lastMinuteLocalDay = backToLocal.ToString("yyyy-MM-dd") });
            Console.WriteLine($"A4 {tzId} {localDay:yyyy-MM-dd}: {startUtc:u} .. {endUtc:u} = {(endUtc - startUtc).TotalHours}h, last minute -> {backToLocal:yyyy-MM-dd}");
        }
        catch (Exception e) { checks.Add(new { tzId, error = e.GetType().Name + ": " + e.Message }); Console.WriteLine($"A4 {tzId}: {e.Message}"); }
    }
    return new { scenario = "A4 timezones", checks };
}

// ---------- helpers ----------
static async Task Exec(string cs, string sql)
{
    await using var c = new SqlConnection(cs); await c.OpenAsync();
    await new SqlCommand(sql, c).ExecuteNonQueryAsync();
}
static async Task<object?> Scalar(string cs, string sql)
{
    await using var c = new SqlConnection(cs); await c.OpenAsync();
    return await new SqlCommand(sql, c).ExecuteScalarAsync();
}
