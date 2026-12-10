using System.Security.Claims;
using FinTrack.Api.Security;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Tax;
using FinTrack.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.Api.Endpoints;

public static class InvoiceEndpoints
{
    public static RouteGroupBuilder MapInvoices(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/invoices").WithTags("Invoices");

        g.MapGet("/", async (FinTrackDbContext db, InvoiceStatus? status, int page = 1, int pageSize = 25) =>
        {
            pageSize = Math.Clamp(pageSize, 1, 100);
            var q = db.Invoices.AsNoTracking();
            if (status is not null) q = q.Where(i => i.Status == status);
            var items = await q.OrderByDescending(i => i.CreatedAt)
                .Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize)
                .ToListAsync();
            return Results.Ok(items.Select(InvoiceDto.From));
        }).RequireAuthorization(Policies.CanRead);

        g.MapGet("/{id:guid}", async (Guid id, FinTrackDbContext db) =>
            await db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) is { } inv
                ? Results.Ok(InvoiceDto.From(inv))
                : Results.NotFound())
         .RequireAuthorization(Policies.CanRead);

        g.MapGet("/tax-preview", (decimal subtotal, Province province, ITaxCalculator tax) =>
            Results.Ok(tax.Calculate(subtotal, province)))
         .RequireAuthorization(Policies.CanRead);

        g.MapPost("/", async (CreateInvoiceRequest req, FinTrackDbContext db, ITaxCalculator tax,
                              ITenantContext tenant, ClaimsPrincipal user) =>
        {
            if (await db.Invoices.AnyAsync(i => i.InvoiceNumber == req.InvoiceNumber))
                return Results.Conflict(new { error = $"Invoice {req.InvoiceNumber} already exists." });

            var t = tax.Calculate(req.Subtotal, req.Province);
            var invoice = new Invoice
            {
                Id = Guid.NewGuid(),
                InvoiceNumber = req.InvoiceNumber.Trim(),
                VendorName = req.VendorName.Trim(),
                Province = req.Province,
                Currency = req.Currency,
                Subtotal = t.Subtotal, Gst = t.Gst, Pst = t.Pst, Hst = t.Hst, Total = t.Total,
                DueDate = req.DueDate,
            };
            db.Invoices.Add(invoice);
            db.Audit(user.Actor(), "invoice.created", nameof(Invoice), invoice.Id);

            var msgId = Guid.NewGuid();
            db.Enqueue(RoutingKeys.InvoiceCreated, msgId, new InvoiceCreated(
                msgId, tenant.TenantId!.Value, invoice.Id, invoice.InvoiceNumber,
                invoice.Total, invoice.Currency, DateTimeOffset.UtcNow));

            await db.SaveChangesAsync();
            return Results.Created($"/api/invoices/{invoice.Id}", InvoiceDto.From(invoice));
        })
        .AddEndpointFilter<ValidationFilter<CreateInvoiceRequest>>()
        .RequireAuthorization(Policies.CanWrite);

        g.MapPost("/{id:guid}/approve", async (Guid id, FinTrackDbContext db, ClaimsPrincipal user) =>
        {
            var inv = await db.Invoices.FirstOrDefaultAsync(i => i.Id == id);
            if (inv is null) return Results.NotFound();
            if (inv.Status != InvoiceStatus.Draft)
                return Results.Conflict(new { error = $"Only draft invoices can be approved; this one is {inv.Status}." });

            inv.Status = InvoiceStatus.Approved;
            db.Audit(user.Actor(), "invoice.approved", nameof(Invoice), inv.Id);
            await db.SaveChangesAsync();
            return Results.Ok(InvoiceDto.From(inv));
        }).RequireAuthorization(Policies.CanApprove);

        return api;   // return the parent group so the next Map* call registers under /api, not under this group
    }

    internal static string Actor(this ClaimsPrincipal user) =>
        user.FindFirst("preferred_username")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "unknown";
}
