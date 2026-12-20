namespace Payments.Api.Data;

public enum PaymentStatus { AwaitingApproval, Released }

public class Company
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
}

public class User
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = "";
}

public class Account
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string Currency { get; set; } = "GBP";
    public decimal DailyLimit { get; set; }
    public string TimeZoneId { get; set; } = "Europe/London";
}

public class Payment
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid AccountId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "GBP";
    public string SupplierName { get; set; } = "";
    public string SupplierBankRef { get; set; } = "";
    public string Reference { get; set; } = "";
    public PaymentStatus Status { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public DateOnly? ReleasedLocalDay { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string RequestHash { get; set; } = "";
}

public class PaymentEvent
{
    public long Id { get; set; }
    public Guid PaymentId { get; set; }
    public string Type { get; set; } = ""; // Created | Released | ApprovalRefused
    public Guid ActorUserId { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset At { get; set; }
}

public class DailySpend
{
    public Guid AccountId { get; set; }
    public DateOnly LocalDay { get; set; }
    public decimal Spent { get; set; }
}
