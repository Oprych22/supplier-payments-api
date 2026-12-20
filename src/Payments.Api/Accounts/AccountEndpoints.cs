using Microsoft.EntityFrameworkCore;
using Payments.Api.Auth;
using Payments.Api.Data;
using Payments.Api.Errors;
using Payments.Api.Payments;

namespace Payments.Api.Accounts;

public static class AccountEndpoints
{
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/accounts/{id:guid}", Get).RequireAuthorization();
        return app;
    }

    static async Task<IResult> Get(HttpContext ctx, Guid id, PaymentsDb db, CurrentUser user, TimeProvider clock, ApprovalService svc)
    {
        var companyId = user.CompanyId;
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId);
        if (a is null) return Problems.Create(ctx, 404, "not_found", "Account not found.");
        var day = LocalDay.For(clock.GetUtcNow(), a.TimeZoneId);
        var headroom = await svc.Headroom(a.Id, a.DailyLimit, day);
        return Results.Ok(new { a.Id, a.Name, a.Currency, DailyLimit = Money.Of(a.DailyLimit), a.TimeZoneId, localDay = day, spentToday = Money.Of(a.DailyLimit - headroom), headroom = Money.Of(headroom) });
    }
}
