namespace FinTrack.Contracts;

/// <summary>Routing keys used on the "fintrack.events" topic exchange.</summary>
public static class RoutingKeys
{
    public const string Exchange = "fintrack.events";
    public const string InvoiceCreated = "invoice.created";
    public const string PaymentRecorded = "payment.recorded";
    public const string PaymentReconciled = "payment.reconciled";
    public const string InvoiceOverdue = "invoice.overdue";
}

public sealed record InvoiceCreated(
    Guid MessageId, Guid TenantId, Guid InvoiceId, string InvoiceNumber,
    decimal Total, string Currency, DateTimeOffset OccurredAt);

public sealed record PaymentRecorded(
    Guid MessageId, Guid TenantId, Guid PaymentId, decimal Amount,
    string Currency, string? Reference, DateTimeOffset OccurredAt);

public sealed record PaymentReconciled(
    Guid MessageId, Guid TenantId, Guid PaymentId, Guid? InvoiceId,
    string Outcome, DateTimeOffset OccurredAt,
    decimal Amount = 0, string Currency = "CAD", string? InvoiceNumber = null, string? Reason = null);

public sealed record InvoiceOverdue(
    Guid MessageId, Guid TenantId, Guid InvoiceId, string InvoiceNumber, string VendorName,
    decimal Total, string Currency, DateOnly DueDate, int DaysOverdue, DateTimeOffset OccurredAt);
