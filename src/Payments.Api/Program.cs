using Microsoft.EntityFrameworkCore;
using Payments.Api;
using Payments.Api.Auth;
using Payments.Api.Accounts;
using Payments.Api.Data;
using Payments.Api.Errors;
using Payments.Api.Observability;
using Payments.Api.Payments;

var builder = WebApplication.CreateBuilder(args);
builder.AddPaymentsTelemetry();
builder.Services.AddDbContext<PaymentsDb>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Payments"), sql => sql.CommandTimeout(4)));
builder.Services.AddPaymentsAuth();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ApprovalService>();

builder.Services.AddProblemDetails();

var app = builder.Build();

if (args.Length > 0 && args[0] == "migrate")
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PaymentsDb>();
    await db.Database.MigrateAsync();
    if (app.Environment.IsDevelopment()) await DevSeed.RunAsync(db);
    return 0;
}

app.Use(async (ctx, next) =>
{
    ctx.Response.OnStarting(() => { ctx.Response.Headers["X-Service-Version"] = ServiceInfo.Version; ctx.Response.Headers["X-Service-Instance"] = Environment.MachineName; return Task.CompletedTask; });
    await next();
});

app.UseExceptionHandler(h => h.Run(async ctx =>
{
    var ex = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    app.Logger.LogError(ex, "Unhandled exception");
    await Problems.Create(ctx, 500, "internal_error", "An unexpected error occurred.").ExecuteAsync(ctx);
}));
app.UseDatabaseExceptionMapper();
app.UseUnauthorizedClaims();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health/live", () => Results.Ok(new { status = "live", version = ServiceInfo.Version, instance = Environment.MachineName }));
app.MapGet("/health/ready", async (PaymentsDb db) =>
{
    try { await db.Database.ExecuteSqlRawAsync("SELECT 1"); return Results.Ok(new { status = "ready" }); }
    catch (Exception ex) { app.Logger.LogWarning(ex, "Readiness check failed"); return Results.StatusCode(503); }
});

app.MapPaymentEndpoints();
app.MapApproveEndpoint();
app.MapAccountEndpoints();

app.Run();
return 0;

public partial class Program { }
