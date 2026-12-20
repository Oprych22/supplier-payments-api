using Payments.Api.Data;

namespace Payments.Api.Payments;

public enum ApproveDecision { UnknownUser, Proceed, NotFound, ForbiddenRole, SelfApproval, AlreadyReleasedByCaller, AlreadyReleased }

public static class ApproveRules
{
    // Company scoping is done by the query that loads the payment, not here.
    public static ApproveDecision Decide(Payment? p, Guid callerId, bool callerHasApprove)
    {
        if (p is null) return ApproveDecision.NotFound;
        if (p.CreatedBy == callerId) return ApproveDecision.SelfApproval;
        if (!callerHasApprove) return ApproveDecision.ForbiddenRole;
        if (p.Status == PaymentStatus.Released)
            return p.ApprovedBy == callerId ? ApproveDecision.AlreadyReleasedByCaller : ApproveDecision.AlreadyReleased;
        return ApproveDecision.Proceed;
    }
}
