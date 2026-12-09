using FinTrack.Contracts;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.Reconciliation;

/// <summary>
/// Scheduled job: finds invoices that have passed their due date and emits one invoice.overdue
/// event per invoice (the Notifications service turns these into reminder emails).
///
/// Safe to run on several replicas: a transaction-scoped PostgreSQL advisory lock means only one
/// instance scans at a time, and OverdueNotifiedAt guarantees each invoice is announced once.
/// </summary>
public sealed class OverdueInvoiceScanner(
    IServiceScopeFactory scopes, IConfiguration config, TimeProvider clock, ILogger<OverdueInvoiceScanner> log) : BackgroundService
{
    private const long AdvisoryLockKey = 0x46_49_4E_54_52_4B; // "FINTRK"

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromMinutes(config.GetValue("Overdue:ScanIntervalMinutes", 60));
        using var timer = new PeriodicTimer(interval);

        await Task.Delay(TimeSpan.FromSeconds(15), ct);   // let the API create the schema on first start
        do
        {
            try { await ScanAsync(ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogError(ex, "Overdue scan failed"); }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    internal async Task<int> ScanAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinTrackDbContext>();
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        // Retrying execution strategy + explicit transaction: run the whole unit inside the strategy.
        var strategy = db.Database.CreateExecutionStrategy();
        var flagged = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var gotLock = await db.Database
                .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({AdvisoryLockKey}) AS \"Value\"")
                .SingleAsync(ct);
            if (!gotLock)
            {
                log.LogDebug("Another instance is scanning for overdue invoices");
                return 0;
            }

            // No tenant is set here, so this job deliberately looks across all tenants.
            var overdue = await db.Invoices.IgnoreQueryFilters()
                .Where(i => (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Approved)
                            && i.DueDate < today && i.OverdueNotifiedAt == null)
                .OrderBy(i => i.DueDate)
                .Take(500)
                .ToListAsync(ct);

            foreach (var inv in overdue)
            {
                inv.OverdueNotifiedAt = now;
                var id = Guid.NewGuid();
                db.Enqueue(RoutingKeys.InvoiceOverdue, id, new InvoiceOverdue(
                    id, inv.TenantId, inv.Id, inv.InvoiceNumber, inv.VendorName, inv.Total, inv.Currency,
                    inv.DueDate, today.DayNumber - inv.DueDate.DayNumber, now));
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return overdue.Count;
        });

        if (flagged > 0) log.LogInformation("Flagged {Count} overdue invoices", flagged);
        return flagged;
    }
}
