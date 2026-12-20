using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Payments.Evals.Harness;

public sealed record ApiResult(int Status, string? Code, double Ms, string Body, string? Instance = null, long EndTicks = 0)
{
    public bool Settled => Status is 200 or 409;
}

/// <summary>Per-case counters. "Measured" calls are the graded ones (approve phase); setup calls only count as requests.</summary>
public sealed class CaseRecorder
{
    int _requests, _inFlight, _maxInFlight;
    long _first = long.MaxValue, _last;
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> StatusCounts = new();
    public readonly System.Collections.Concurrent.ConcurrentBag<double> ApproveMs = new();
    public int Requests => _requests;
    public int MaxInFlight => _maxInFlight;
    public double WallMs => _last == 0 ? 0 : (_last - _first) * 1000.0 / Stopwatch.Frequency;

    internal void Count() => Interlocked.Increment(ref _requests);

    internal void Begin()
    {
        var n = Interlocked.Increment(ref _inFlight);
        int cur;
        while (n > (cur = _maxInFlight)) Interlocked.CompareExchange(ref _maxInFlight, n, cur);
        var t = Stopwatch.GetTimestamp();
        long f;
        while (t < (f = Interlocked.Read(ref _first))) Interlocked.CompareExchange(ref _first, t, f);
    }

    internal void End(int status, bool approve, double ms)
    {
        Interlocked.Decrement(ref _inFlight);
        Interlocked.Exchange(ref _last, Stopwatch.GetTimestamp());
        StatusCounts.AddOrUpdate(status.ToString(), 1, (_, v) => v + 1);
        if (approve) ApproveMs.Add(ms);
    }
}

public sealed class ApiClient(HttpClient http, TraceLog trace, CaseRecorder rec, string caseId, int run)
{
    public CaseRecorder Rec => rec;

    public async Task<ApiResult> SendAsync(HttpMethod method, string path, string? token = null, object? body = null,
        string? idempotencyKey = null, bool measured = false, bool approve = false)
    {
        rec.Count();
        if (measured) rec.Begin();
        var sw = Stopwatch.StartNew();
        int status; string? code = null; string text = ""; string? instance = null;
        try
        {
            using var req = new HttpRequestMessage(method, EvalEnv.BaseUrl + path);
            if (token != null) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            if (idempotencyKey != null) req.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
            if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var resp = await http.SendAsync(req);
            status = (int)resp.StatusCode;
            text = await resp.Content.ReadAsStringAsync();
            code = ExtractCode(text);
            if (resp.Headers.TryGetValues("X-Service-Instance", out var vals)) instance = vals.First();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            status = 0; code = "network_error";
        }
        sw.Stop();
        var ms = sw.Elapsed.TotalMilliseconds;
        if (measured) rec.End(status, approve, ms);
        trace.Add(run, caseId, method.Method, path, status, ms, instance);
        return new ApiResult(status, code, ms, text, instance, Stopwatch.GetTimestamp());
    }

    static string? ExtractCode(string text)
    {
        if (text.Length == 0 || text[0] != '{') return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    public Task<ApiResult> ApproveAsync(Guid paymentId, string? token) =>
        SendAsync(HttpMethod.Post, $"/payments/{paymentId}/approve", token, measured: true, approve: true);

    /// <summary>Creates payments through the API (201 expected), 16 at a time. Not measured.</summary>
    public async Task<List<Guid>> CreatePaymentsAsync(Guid accountId, IReadOnlyList<decimal> amounts, string creatorToken)
    {
        var ids = new Guid[amounts.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, amounts.Count), new ParallelOptions { MaxDegreeOfParallelism = 16 }, async (i, _) =>
        {
            var key = $"{caseId}-{run}-{Guid.NewGuid():N}";
            var r = await SendAsync(HttpMethod.Post, "/payments", creatorToken, new
            {
                accountId,
                amount = amounts[i],
                supplierName = "Eval Supplier Ltd",
                supplierBankRef = "GB00EVAL00000001",
                reference = $"eval-{i}"
            }, key);
            if (r.Status != 201) throw new SetupException($"create payment {i} returned {r.Status} {r.Code}");
            using var doc = JsonDocument.Parse(r.Body);
            ids[i] = doc.RootElement.GetProperty("id").GetGuid();
        });
        return [.. ids];
    }

    /// <summary>Starts every call behind one gate. onNthResponse fires (not awaited here) when the nth response lands.</summary>
    public static async Task<(ApiResult[] Results, Task? Hook)> BurstAsync(int count, Func<int, Task<ApiResult>> call,
        int nth = 0, Func<Task>? onNthResponse = null)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int done = 0; Task? hook = null;
        var tasks = Enumerable.Range(0, count).Select(i => Task.Run(async () =>
        {
            await gate.Task;
            var r = await call(i);
            if (onNthResponse != null && Interlocked.Increment(ref done) == nth) hook = Task.Run(onNthResponse);
            return r;
        })).ToArray();
        await Task.Delay(300);
        gate.SetResult();
        var results = await Task.WhenAll(tasks);
        return (results, hook);
    }
}

public static class Paced
{
    /// <summary>Starts one call every intervalMs (no gate) so load keeps arriving while a fault happens. onNthResponse fires once on the nth response.</summary>
    public static async Task<(ApiResult[] Results, Task? Hook)> RunAsync(int count, int intervalMs, Func<int, Task<ApiResult>> call,
        int nth, Func<Task> onNthResponse)
    {
        int done = 0; Task? hook = null;
        var tasks = new Task<ApiResult>[count];
        for (var i = 0; i < count; i++)
        {
            var idx = i;
            tasks[i] = Task.Run(async () =>
            {
                var r = await call(idx);
                if (Interlocked.Increment(ref done) == nth) hook = Task.Run(onNthResponse);
                return r;
            });
            await Task.Delay(intervalMs);
        }
        var results = await Task.WhenAll(tasks);
        return (results, hook);
    }
}

public sealed class SetupException(string message) : Exception(message);
