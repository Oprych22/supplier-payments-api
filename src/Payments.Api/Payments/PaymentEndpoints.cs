using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Payments.Api.Auth;
using Payments.Api.Data;
using Payments.Api.Errors;

namespace Payments.Api.Payments;

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/payments", Create).RequireAuthorization("enter");
        app.MapGet("/payments/{id:guid}", Get).RequireAuthorization();
        app.MapGet("/payments", List).RequireAuthorization();
        return app;
    }

    static async Task<IResult> Create(HttpContext ctx, PaymentsDb db, CurrentUser user, TimeProvider clock,
        [FromHeader(Name = "Idempotency-Key")] string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return Problems.Create(ctx, 400, "idempotency_key_required", "The Idempotency-Key header is required.");
        if (key.Length > 100)
            return Problems.Create(ctx, 400, "validation_failed", "Idempotency-Key must be 1-100 characters.");
        CreatePaymentRequest? body;
        try { body = await ctx.Request.ReadFromJsonAsync<CreatePaymentRequest>(); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or BadHttpRequestException or InvalidOperationException) { body = null; }
        if (body is null || CreatePaymentValidator.Validate(body) is { } code)
            return Problems.Create(ctx, 400, "validation_failed", "The payment request is not valid.");

        var companyId = user.CompanyId;
        var userId = user.UserId;
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.CompanyId == companyId))
            return Problems.Create(ctx, 403, "unknown_user", "The token's user does not exist in the token's company.");
        var hash = RequestHash.Compute(body);

        var existing = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == companyId && p.IdempotencyKey == key);
        if (existing != null) return Replay(ctx, existing, hash);

        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == body.AccountId && a.CompanyId == companyId);
        if (account is null) return Problems.Create(ctx, 404, "not_found", "Account not found.");
        if (body.Amount > account.DailyLimit)
            return Problems.Create(ctx, 422, "exceeds_daily_limit", "The amount exceeds the account's daily limit.");

        var now = clock.GetUtcNow();
        var payment = new Payment
        {
            Id = Guid.NewGuid(), CompanyId = companyId, AccountId = account.Id, Amount = body.Amount,
            Currency = account.Currency, SupplierName = body.SupplierName, SupplierBankRef = body.SupplierBankRef,
            Reference = body.Reference ?? "", Status = PaymentStatus.AwaitingApproval, CreatedBy = userId,
            CreatedAt = now, IdempotencyKey = key, RequestHash = hash,
        };
        db.Payments.Add(payment);
        db.PaymentEvents.Add(new PaymentEvent { PaymentId = payment.Id, Type = "Created", ActorUserId = userId, At = now });
        try
        {
            await db.SaveChangesAsync(); // one transaction: payment + Created event
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            db.ChangeTracker.Clear();
            var winner = await db.Payments.AsNoTracking().FirstAsync(p => p.CompanyId == companyId && p.IdempotencyKey == key);
            return Replay(ctx, winner, hash);
        }
        Observability.Telemetry.RecordCreated();
        return Results.Created($"/payments/{payment.Id}", PaymentDto.From(payment));
    }

    static IResult Replay(HttpContext ctx, Payment existing, string hash) =>
        existing.RequestHash == hash
            ? Results.Ok(PaymentDto.From(existing))
            : Problems.Create(ctx, 422, "idempotency_key_conflict", "This Idempotency-Key was already used with a different request.");

    static async Task<IResult> Get(HttpContext ctx, Guid id, PaymentsDb db, CurrentUser user)
    {
        var companyId = user.CompanyId;
        var p = await db.Payments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId);
        return p is null ? Problems.Create(ctx, 404, "not_found", "Payment not found.") : Results.Ok(PaymentDto.From(p));
    }

    static async Task<IResult> List(HttpContext ctx, PaymentsDb db, CurrentUser user,
        string? status, int? page, int? pageSize)
    {
        var companyId = user.CompanyId;
        var pg = page ?? 1;
        var size = pageSize ?? 50;
        if (pg < 1 || size < 1 || size > 200)
            return Problems.Create(ctx, 400, "validation_failed", "page must be >= 1 and pageSize 1-200.");
        var q = db.Payments.AsNoTracking().Where(p => p.CompanyId == companyId);
        if (status != null)
        {
            if (!Enum.TryParse<PaymentStatus>(status, true, out var s) || !Enum.IsDefined(s))
                return Problems.Create(ctx, 400, "validation_failed", "Unknown status.");
            q = q.Where(p => p.Status == s);
        }
        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).Skip((pg - 1) * size).Take(size).ToListAsync();
        return Results.Ok(new { items = rows.Select(PaymentDto.From), page = pg, pageSize = size, total });
    }
}
