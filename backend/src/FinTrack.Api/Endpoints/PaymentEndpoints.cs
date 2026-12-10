using System.Security.Claims;
using FinTrack.Api.Security;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.Api.Endpoints;

public static class PaymentEndpoints
{
    public static RouteGroupBuilder MapPayments(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/payments").WithTags("Payments");

        g.MapGet("/", async (FinTrackDbContext db, PaymentStatus? status) =>
        {
            var q = db.Payments.AsNoTracking();
            if (status is not null) q = q.Where(p => p.Status == status);
            var items = await q.OrderByDescending(p => p.ReceivedOn).Take(200).ToListAsync();
            return Results.Ok(items.Select(PaymentDto.From));
        }).RequireAuthorization(Policies.CanRead);

        // Recording a payment only stores it and emits an event; matching happens asynchronously
        // in the Reconciliation service, so the API stays fast and the matcher can scale on its own.
        g.MapPost("/", async (RecordPaymentRequest req, FinTrackDbContext db, ITenantContext tenant, ClaimsPrincipal user) =>
        {
            var payment = new Payment
            {
                Id = Guid.NewGuid(),
                Amount = Math.Round(req.Amount, 2, MidpointRounding.AwayFromZero),
                Currency = req.Currency,
                Reference = req.Reference?.Trim(),
                ReceivedOn = req.ReceivedOn,
            };
            db.Payments.Add(payment);
            db.Audit(user.Actor(), "payment.recorded", nameof(Payment), payment.Id);

            var msgId = Guid.NewGuid();
            db.Enqueue(RoutingKeys.PaymentRecorded, msgId, new PaymentRecorded(
                msgId, tenant.TenantId!.Value, payment.Id, payment.Amount, payment.Currency,
                payment.Reference, DateTimeOffset.UtcNow));

            await db.SaveChangesAsync();
            return Results.Accepted($"/api/payments/{payment.Id}", PaymentDto.From(payment));
        })
        .AddEndpointFilter<ValidationFilter<RecordPaymentRequest>>()
        .RequireAuthorization(Policies.CanWrite);

        // Manual resolution of the review queue.
        g.MapPost("/{id:guid}/resolve", async (Guid id, ResolvePaymentRequest req, FinTrackDbContext db, ClaimsPrincipal user) =>
        {
            var payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == id);
            if (payment is null) return Results.NotFound();
            if (payment.Status == PaymentStatus.Matched)
                return Results.Conflict(new { error = "This payment is already matched." });

            var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == req.InvoiceId);
            if (invoice is null) return Results.NotFound(new { error = "Invoice not found." });
            if (invoice.Status is InvoiceStatus.Paid or InvoiceStatus.Void)
                return Results.Conflict(new { error = $"Invoice {invoice.InvoiceNumber} is {invoice.Status}." });

            payment.Status = PaymentStatus.Matched;
            payment.MatchedInvoiceId = invoice.Id;
            payment.ReviewReason = null;
            invoice.Status = InvoiceStatus.Paid;
            invoice.PaidByPaymentId = payment.Id;
            db.Audit(user.Actor(), "payment.resolved_manually", nameof(Payment), payment.Id);
            await db.SaveChangesAsync();
            return Results.Ok(PaymentDto.From(payment));
        }).RequireAuthorization(Policies.CanApprove);

        return api;   // return the parent group so the next Map* call registers under /api, not under this group
    }
}
