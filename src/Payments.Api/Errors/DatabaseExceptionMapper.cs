using Microsoft.Data.SqlClient;

namespace Payments.Api.Errors;

public static class DatabaseExceptionMapper
{
    static readonly HashSet<int> TransientNumbers = [-2, 53, 64, 233, 1205, 4060, 10053, 10054, 10060, 40613];

    public static bool IsTransient(Exception e)
    {
        for (var x = e; x != null; x = x.InnerException!)
        {
            if (IsDroppedConnection(x)) return true;
            if (x is SqlException s && (TransientNumbers.Contains(s.Number) || s.Errors.Cast<SqlError>().Any(er => TransientNumbers.Contains(er.Number))))
                return true;
            if (x is TimeoutException) return true;
            if (x is InvalidOperationException && IsBrokenConnection(x.Message)) return true;
            if (x.InnerException is null) break;
        }
        return false;
    }

    /// <summary>A SqlException caused by an IOException/SocketException: the server dropped the connection (reset, stop/start).</summary>
    public static bool IsDroppedConnection(Exception e)
    {
        if (e is not SqlException) return false;
        for (var x = e.InnerException; x != null; x = x.InnerException)
            if (x is IOException or System.Net.Sockets.SocketException) return true;
        return false;
    }

    // SqlClient/EF raise InvalidOperationException for a closed or broken connection, e.g. "The connection is closed.".
    static bool IsBrokenConnection(string m) =>
        (m.Contains("connection", StringComparison.OrdinalIgnoreCase) &&
         (m.Contains("closed", StringComparison.OrdinalIgnoreCase) || m.Contains("broken", StringComparison.OrdinalIgnoreCase))) ||
        // Pool exhausted: "Timeout expired. The timeout period elapsed prior to obtaining a connection from the pool."
        m.Contains("prior to obtaining a connection from the pool", StringComparison.OrdinalIgnoreCase);

    /// <summary>Transient database failures become 503 database_unavailable with Retry-After: 2.</summary>
    public static IApplicationBuilder UseDatabaseExceptionMapper(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            try { await next(); }
            catch (Exception ex) when (IsTransient(ex) && !ctx.Response.HasStarted)
            {
                ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Payments.Api.Database")
                    .LogWarning(ex, "Database unavailable, returning 503");
                ctx.Response.Clear();
                ctx.Response.Headers["Retry-After"] = "2";
                await Problems.Create(ctx, 503, "database_unavailable", "The database is temporarily unavailable; retry shortly.").ExecuteAsync(ctx);
            }
        });
}
