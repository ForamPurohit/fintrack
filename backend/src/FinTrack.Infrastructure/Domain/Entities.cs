namespace FinTrack.Infrastructure.Domain;

public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

public enum Province { AB, BC, MB, NB, NL, NS, NT, NU, ON, PE, QC, SK, YT }

public enum InvoiceStatus { Draft, Approved, Paid, Void }

public enum PaymentStatus { Unmatched, Matched, NeedsReview }

public class Tenant
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public Province HomeProvince { get; set; }
    public string BillingEmail { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Invoice : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public string VendorName { get; set; } = "";
    public Province Province { get; set; }
    public string Currency { get; set; } = "CAD";
    public decimal Subtotal { get; set; }
    public decimal Gst { get; set; }
    public decimal Pst { get; set; }
    public decimal Hst { get; set; }
    public decimal Total { get; set; }
    public DateOnly DueDate { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    public Guid? PaidByPaymentId { get; set; }
    public DateTimeOffset? OverdueNotifiedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Payment : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "CAD";
    public string? Reference { get; set; }
    public DateOnly ReceivedOn { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Unmatched;
    public Guid? MatchedInvoiceId { get; set; }
    public string? ReviewReason { get; set; }

    /// <summary>Hash of a bank statement line, so re-importing the same file never creates duplicates.</summary>
    public string? ImportFingerprint { get; set; }
}

/// <summary>Append-only audit trail (who did what, when) to support PIPEDA accountability.</summary>
public class AuditEntry : ITenantOwned
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Transactional outbox row, written in the same transaction as the business change.</summary>
public class OutboxMessage
{
    public Guid Id { get; set; }
    public string RoutingKey { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? PublishedAt { get; set; }
    public int Attempts { get; set; }
}

/// <summary>Inbox table for idempotent consumers: a message id is processed at most once per consumer.</summary>
public class ProcessedMessage
{
    public Guid MessageId { get; set; }
    public string Consumer { get; set; } = "";
    public DateTimeOffset ProcessedAt { get; set; } = DateTimeOffset.UtcNow;
}
