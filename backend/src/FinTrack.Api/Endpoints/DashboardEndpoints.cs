using FinTrack.Api.Security;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.Api.Endpoints;

public static class DashboardEndpoints
{
    public static RouteGroupBuilder MapDashboard(this RouteGroupBuilder api)
    {
        api.MapGet("/dashboard", async (FinTrackDbContext db, TimeProvider clock) =>
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            var open = db.Invoices.Where(i => i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Approved);

            var dto = new DashboardDto(
                OpenInvoices: await open.CountAsync(),
                OpenAmount: await open.SumAsync(i => (decimal?)i.Total) ?? 0m,
                OverdueInvoices: await open.CountAsync(i => i.DueDate < today),
                PaymentsNeedingReview: await db.Payments.CountAsync(p => p.Status == PaymentStatus.NeedsReview),
                PaidThisMonth: await db.Payments
                    .Where(p => p.Status == PaymentStatus.Matched && p.ReceivedOn >= monthStart)
                    .SumAsync(p => (decimal?)p.Amount) ?? 0m);
            return Results.Ok(dto);
        }).WithTags("Dashboard").RequireAuthorization(Policies.CanRead);

        return api;
    }
}
