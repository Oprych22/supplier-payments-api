using Payments.Api.Data;
using Payments.Api.Payments;
namespace Payments.UnitTests;
public class ApproveRulesTests
{
    static readonly Guid Creator = Guid.NewGuid(), Caller = Guid.NewGuid(), Other = Guid.NewGuid();
    static Payment P(PaymentStatus s = PaymentStatus.AwaitingApproval, Guid? approver = null) =>
        new() { CreatedBy = Creator, Status = s, ApprovedBy = approver };

    [Fact] public void Unknown_payment_is_not_found() => Assert.Equal(ApproveDecision.NotFound, ApproveRules.Decide(null, Caller, true));
    [Fact] public void Creator_cannot_approve() => Assert.Equal(ApproveDecision.SelfApproval, ApproveRules.Decide(P(), Creator, true));
    [Fact] public void Missing_role_is_forbidden() => Assert.Equal(ApproveDecision.ForbiddenRole, ApproveRules.Decide(P(), Caller, false));
    [Fact] public void Same_approver_retry() => Assert.Equal(ApproveDecision.AlreadyReleasedByCaller, ApproveRules.Decide(P(PaymentStatus.Released, Caller), Caller, true));
    [Fact] public void Released_by_other() => Assert.Equal(ApproveDecision.AlreadyReleased, ApproveRules.Decide(P(PaymentStatus.Released, Other), Caller, true));
    [Fact] public void Awaiting_proceeds() => Assert.Equal(ApproveDecision.Proceed, ApproveRules.Decide(P(), Caller, true));
}
