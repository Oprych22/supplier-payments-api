using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Payments.Api.Errors;
namespace Payments.UnitTests;
public class DatabaseExceptionMapperTests
{
    [Fact] public void Timeout_is_transient() => Assert.True(DatabaseExceptionMapper.IsTransient(new TimeoutException()));
    [Fact] public void Closed_connection_is_transient() =>
        Assert.True(DatabaseExceptionMapper.IsTransient(new InvalidOperationException("Invalid operation. The connection is closed.")));
    [Fact] public void Unrelated_invalid_operation_is_not() =>
        Assert.False(DatabaseExceptionMapper.IsTransient(new InvalidOperationException("Sequence contains no elements; see connection string docs")));
    [Fact] public void Wrapped_timeout_is_transient() =>
        Assert.True(DatabaseExceptionMapper.IsTransient(new Exception("x", new TimeoutException())));
    [Fact] public void Pool_timeout_is_transient() =>
        Assert.True(DatabaseExceptionMapper.IsTransient(new InvalidOperationException(
            "Timeout expired.  The timeout period elapsed prior to obtaining a connection from the pool.  This may have occurred because all pooled connections were in use and max pool size was reached.")));
    [Fact] public void Argument_is_not() => Assert.False(DatabaseExceptionMapper.IsTransient(new ArgumentException()));
}

public class ProblemDetailsForUnexpectedErrorsTests : IClassFixture<ProblemDetailsForUnexpectedErrorsTests.Factory>
{
    public class Factory : Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder b)
        {
            b.UseSetting("Jwt:SigningKey", Convert.ToBase64String(new byte[32]));
            b.ConfigureServices(s => s.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, Boom>());
        }
    }
    // Runs after the app's pipeline, so it only sees requests no endpoint handled; exceptions thrown here reach the handler.
    class Boom : Microsoft.AspNetCore.Hosting.IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Run(_ => throw new InvalidOperationException("boom"));
        };
    }
    readonly Factory _f;
    public ProblemDetailsForUnexpectedErrorsTests(Factory f) => _f = f;

    [Fact]
    public async Task Unexpected_exception_is_problem_details_500()
    {
        var c = _f.CreateClient();
        var r = await c.GetAsync("/__boom");
        Assert.Equal(System.Net.HttpStatusCode.InternalServerError, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Contains("\"code\":\"internal_error\"", body);
        Assert.Contains("traceId", body);
    }
}

public class DroppedConnectionTests
{
    // SqlException has no public constructor; build an empty one and give it an inner exception by reflection.
    static SqlException SqlWithInner(Exception? inner)
    {
        var e = (SqlException)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SqlException));
        if (inner != null)
            typeof(Exception).GetField("_innerException", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(e, inner);
        return e;
    }

    [Fact] public void Sql_with_io_inner_is_dropped_connection() =>
        Assert.True(DatabaseExceptionMapper.IsDroppedConnection(SqlWithInner(new IOException("Unable to read data from the transport connection", new System.Net.Sockets.SocketException(104)))));
    [Fact] public void Sql_with_socket_inner_is_dropped_connection() =>
        Assert.True(DatabaseExceptionMapper.IsDroppedConnection(SqlWithInner(new System.Net.Sockets.SocketException(104))));
    [Fact] public void Sql_without_io_cause_is_not() =>
        Assert.False(DatabaseExceptionMapper.IsDroppedConnection(SqlWithInner(null)));
    [Fact] public void Io_without_sql_is_not() =>
        Assert.False(DatabaseExceptionMapper.IsDroppedConnection(new IOException("disk")));
    [Fact] public void Wrapped_sql_io_is_transient() =>
        Assert.True(DatabaseExceptionMapper.IsTransient(new Exception("ef", SqlWithInner(new IOException("reset")))));
}
