using System.Globalization;
using System.Text;
using FinTrack.Api.Security;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.Api.Endpoints;

public sealed record AuditEntryDto(long Id, string Actor, string Action, string EntityType, Guid EntityId, DateTimeOffset At);

public static class ReportingEndpoints
{
    public static RouteGroupBuilder MapReporting(this RouteGroupBuilder api)
    {
        // Who did what, newest first, with simple filters. Admin only.
        api.MapGet("/audit", async (FinTrackDbContext db, string? actor, string? action, DateTimeOffset? before, int take = 100) =>
        {
            var q = db.AuditEntries.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(actor)) q = q.Where(a => a.Actor == actor);
            if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action.StartsWith(action));
            if (before is not null) q = q.Where(a => a.At < before);

            var items = await q.OrderByDescending(a => a.At).Take(Math.Clamp(take, 1, 500))
                .Select(a => new AuditEntryDto(a.Id, a.Actor, a.Action, a.EntityType, a.EntityId, a.At))
                .ToListAsync();
            return Results.Ok(items);
        }).RequireAuthorization(Policies.CanApprove).WithTags("Audit");

        // Accountant-friendly export. Streams rows so large tenants don't load everything into memory.
        api.MapGet("/invoices/export", async (FinTrackDbContext db, HttpContext http, InvoiceStatus? status) =>
        {
            http.Response.ContentType = "text/csv; charset=utf-8";
            http.Response.Headers.ContentDisposition = $"attachment; filename=\"invoices-{DateTime.UtcNow:yyyyMMdd}.csv\"";

            await using var writer = new StreamWriter(http.Response.Body, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            await writer.WriteLineAsync("Invoice number,Vendor,Province,Currency,Subtotal,GST,PST/QST/RST,HST,Total,Due date,Status");

            var q = db.Invoices.AsNoTracking();
            if (status is not null) q = q.Where(i => i.Status == status);

            await foreach (var i in q.OrderBy(i => i.DueDate).AsAsyncEnumerable())
            {
                await writer.WriteLineAsync(string.Join(',',
                    Csv(i.InvoiceNumber), Csv(i.VendorName), i.Province, i.Currency,
                    Num(i.Subtotal), Num(i.Gst), Num(i.Pst), Num(i.Hst), Num(i.Total),
                    i.DueDate.ToString("yyyy-MM-dd"), i.Status));
            }
        }).RequireAuthorization(Policies.CanRead).WithTags("Invoices");

        return api;
    }

    private static string Num(decimal d) => d.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Quotes when needed and neutralises spreadsheet formula injection (=, +, -, @).</summary>
    internal static string Csv(string value)
    {
        if (value.Length > 0 && "=+-@".Contains(value[0])) value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
