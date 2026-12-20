using Payments.Api.Auth;
using Payments.Api.Errors;
using Payments.Api.Observability;

namespace Payments.Api.Payments;

public static class ApproveEndpoint
{
    public static IEndpointRouteBuilder MapApproveEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapPost("/payments/{id:guid}/approve", Approve).RequireAuthorization();
        return app;
    }

    static async Task<IResult> Approve(HttpContext ctx, Guid id, ApprovalService svc, CurrentUser user)
    {
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        ApproveResult? r = null;
        try { r = await svc.ApproveAsync(id, user.CompanyId, user.UserId, user.Has(Roles.Approve)); }
        finally { Telemetry.RecordApprove(r, t0); } // timed even when it throws
        return r switch
        {
            ApproveResult.Released x => Results.Ok(PaymentDto.From(x.Payment)),
            ApproveResult.AlreadyReleasedBySameApprover x => Results.Ok(PaymentDto.From(x.Payment)),
            ApproveResult.AlreadyReleased => Problems.Create(ctx, 409, "already_released", "The payment was already released by another approver."),
            ApproveResult.LimitExceeded x => Problems.Create(ctx, 409, "limit_exceeded", "Releasing this payment would exceed the account's daily limit.", new { Headroom = Money.Of(x.Headroom) }),
            ApproveResult.Refused { Decision: ApproveDecision.UnknownUser } => Problems.Create(ctx, 403, "unknown_user", "The token's user does not exist in the token's company."),
            ApproveResult.Refused { Decision: ApproveDecision.NotFound } => Problems.Create(ctx, 404, "not_found", "Payment not found."),
            ApproveResult.Refused { Decision: ApproveDecision.SelfApproval } => Problems.Create(ctx, 403, "self_approval", "You cannot approve a payment you created."),
            _ => Problems.Create(ctx, 403, "forbidden_role", "You do not have the role required for this action."),
        };
    }
}
