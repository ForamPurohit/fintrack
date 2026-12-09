using System.ComponentModel.DataAnnotations;
using FinTrack.Infrastructure.Domain;

namespace FinTrack.Api.Endpoints;

public sealed record CreateInvoiceRequest(
    [property: Required, StringLength(50)] string InvoiceNumber,
    [property: Required, StringLength(200)] string VendorName,
    Province Province,
    [property: Range(0.01, 10_000_000)] decimal Subtotal,
    DateOnly DueDate,
    [property: RegularExpression("^(CAD|USD)$")] string Currency = "CAD");

public sealed record RecordPaymentRequest(
    [property: Range(0.01, 10_000_000)] decimal Amount,
    DateOnly ReceivedOn,
    [property: StringLength(200)] string? Reference,
    [property: RegularExpression("^(CAD|USD)$")] string Currency = "CAD");

public sealed record ResolvePaymentRequest(Guid InvoiceId);

public sealed record InvoiceDto(
    Guid Id, string InvoiceNumber, string VendorName, string Province, string Currency,
    decimal Subtotal, decimal Gst, decimal Pst, decimal Hst, decimal Total,
    DateOnly DueDate, string Status)
{
    public static InvoiceDto From(Invoice i) => new(
        i.Id, i.InvoiceNumber, i.VendorName, i.Province.ToString(), i.Currency,
        i.Subtotal, i.Gst, i.Pst, i.Hst, i.Total, i.DueDate, i.Status.ToString());
}

public sealed record PaymentDto(
    Guid Id, decimal Amount, string Currency, string? Reference, DateOnly ReceivedOn,
    string Status, Guid? MatchedInvoiceId, string? ReviewReason)
{
    public static PaymentDto From(Payment p) => new(
        p.Id, p.Amount, p.Currency, p.Reference, p.ReceivedOn,
        p.Status.ToString(), p.MatchedInvoiceId, p.ReviewReason);
}

public sealed record DashboardDto(
    int OpenInvoices, decimal OpenAmount, int OverdueInvoices,
    int PaymentsNeedingReview, decimal PaidThisMonth);
