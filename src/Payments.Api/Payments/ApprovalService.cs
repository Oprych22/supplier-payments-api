using Microsoft.EntityFrameworkCore;
using Payments.Api.Data;

namespace Payments.Api.Payments;

public abstract record ApproveResult
{
    public sealed record Released(Payment Payment) : ApproveResult;
    public sealed record AlreadyReleasedBySameApprover(Payment Payment) : ApproveResult;
    public sealed record AlreadyReleased : ApproveResult;
    public sealed record LimitExceeded(decimal Headroom) : ApproveResult;
    public sealed record Refused(ApproveDecision Decision) : ApproveResult;
}

public sealed class ApprovalService(PaymentsDb db, TimeProvider clock, ILogger<ApprovalService> log)
{
    Guid? _accountId;

    /// <summary>True when the token's user exists in the token's company (one indexed read).</summary>
    public Task<bool> UserExists(Guid userId, Guid companyId) => db.Users.AnyAsync(u => u.Id == userId && u.CompanyId == companyId);

    public async Task<ApproveResult> ApproveAsync(Guid paymentId, Guid companyId, Guid callerId, bool callerHasApprove)
    {
        var result = await ApproveCoreAsync(paymentId, companyId, callerId, callerHasApprove);
        log.LogInformation("approve {outcome} paymentId={paymentId} accountId={accountId}", Outcome(result), paymentId, _accountId);
        return result;
    }

    static string Outcome(ApproveResult r) => r switch
    {
        ApproveResult.Released or ApproveResult.AlreadyReleasedBySameApprover => "released",
        ApproveResult.AlreadyReleased => "already_released",
        ApproveResult.LimitExceeded => "limit_exceeded",
        ApproveResult.Refused { Decision: ApproveDecision.SelfApproval } => "self_approval",
        ApproveResult.Refused { Decision: ApproveDecision.NotFound } => "not_found",
        ApproveResult.Refused { Decision: ApproveDecision.UnknownUser } => "unknown_user",
        _ => "forbidden_role",
    };

    async Task<ApproveResult> ApproveCoreAsync(Guid paymentId, Guid companyId, Guid callerId, bool callerHasApprove)
    {
        if (!await UserExists(callerId, companyId)) return new ApproveResult.Refused(ApproveDecision.UnknownUser);
        var p = await Load(paymentId, companyId);
        _accountId = p?.AccountId;
        var decision = ApproveRules.Decide(p, callerId, callerHasApprove);
        var early = Map(decision, p);
        if (early != null) return early;
        ArgumentNullException.ThrowIfNull(p);

        var timeZoneId = await db.Accounts.AsNoTracking().Where(a => a.Id == p.AccountId).Select(a => a.TimeZoneId).FirstAsync();
        var now = clock.GetUtcNow();
        var day = LocalDay.For(now, timeZoneId);

        await using var tx = await db.Database.BeginTransactionAsync();

        // Claim the payment first: a losing concurrent approver stops here.
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE Payments SET Status = 'Released', ApprovedBy = {callerId}, ReleasedAt = {now}, ReleasedLocalDay = {day}
            WHERE Id = {paymentId} AND CompanyId = {companyId} AND Status = 'AwaitingApproval'");
        if (claimed == 0)
        {
            await tx.RollbackAsync();
            var again = await Load(paymentId, companyId);
            return Map(ApproveRules.Decide(again, callerId, callerHasApprove), again)
                ?? new ApproveResult.AlreadyReleased();
        }

        // Make sure today's spend row exists.
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO DailySpend (AccountId, LocalDay, Spent)
            SELECT {p.AccountId}, {day}, 0
            WHERE NOT EXISTS (SELECT 1 FROM DailySpend WITH (UPDLOCK, HOLDLOCK) WHERE AccountId = {p.AccountId} AND LocalDay = {day})");

        var spent = await db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE DailySpend SET Spent = Spent + {p.Amount}
            WHERE AccountId = {p.AccountId} AND LocalDay = {day}
              AND Spent + {p.Amount} <= (SELECT DailyLimit FROM Accounts WHERE Id = {p.AccountId})");
        if (spent == 0)
        {
            await tx.RollbackAsync();
            var headroom = await Headroom(p.AccountId, day);
            await using var tx2 = await db.Database.BeginTransactionAsync();
            db.PaymentEvents.Add(new PaymentEvent { PaymentId = paymentId, Type = "ApprovalRefused", ActorUserId = callerId, Reason = "limit_exceeded", At = now });
            await db.SaveChangesAsync();
            await tx2.CommitAsync();
            return new ApproveResult.LimitExceeded(headroom);
        }

        db.PaymentEvents.Add(new PaymentEvent { PaymentId = paymentId, Type = "Released", ActorUserId = callerId, At = now });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        db.ChangeTracker.Clear();
        return new ApproveResult.Released((await Load(paymentId, companyId))!);
    }

    public async Task<decimal> Headroom(Guid accountId, DateOnly day)
    {
        // Refusal / read path only: the limit is never read here on the approve success path.
        var limit = await db.Accounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => a.DailyLimit).FirstAsync();
        return await Headroom(accountId, limit, day);
    }

    public async Task<decimal> Headroom(Guid accountId, decimal limit, DateOnly day)
    {
        var spent = await db.DailySpend.AsNoTracking()
            .Where(d => d.AccountId == accountId && d.LocalDay == day).Select(d => (decimal?)d.Spent).FirstOrDefaultAsync() ?? 0m;
        return limit - spent;
    }

    Task<Payment?> Load(Guid id, Guid companyId) =>
        db.Payments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId);

    static ApproveResult? Map(ApproveDecision d, Payment? p) => d switch
    {
        ApproveDecision.Proceed => null,
        ApproveDecision.AlreadyReleasedByCaller => new ApproveResult.AlreadyReleasedBySameApprover(p!),
        ApproveDecision.AlreadyReleased => new ApproveResult.AlreadyReleased(),
        _ => new ApproveResult.Refused(d),
    };
}
