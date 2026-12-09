using System.Text.Json;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Domain;
using FinTrack.IntegrationTests.Support;
using FinTrack.Reconciliation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinTrack.IntegrationTests.Workers;

[Collection(WorkerCollection.Name)]
public class OverdueInvoiceScannerTests(WorkerFixture fx) : IDisposable
{
    private readonly ServiceProvider _services = fx.Services();
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    public void Dispose() => _services.Dispose();

    private OverdueInvoiceScanner NewScanner() => new(
        _services.GetRequiredService<IServiceScopeFactory>(), fx.Configuration(), TimeProvider.System,
        NullLogger<OverdueInvoiceScanner>.Instance);

    private async Task<Invoice> SeedAsync(Guid tenant, Invoice invoice)
    {
        await using var db = fx.Db(tenant);
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        return invoice;
    }

    private async Task<List<InvoiceOverdue>> OverdueEventsFor(Guid invoiceId)
    {
        await using var db = fx.Db();
        var rows = await db.Outbox.Where(o => o.RoutingKey == RoutingKeys.InvoiceOverdue).ToListAsync();
        return rows.Select(r => JsonSerializer.Deserialize<InvoiceOverdue>(r.Payload)!).Where(e => e.InvoiceId == invoiceId).ToList();
    }

    [Fact]
    public async Task Flags_overdue_invoices_in_every_tenant_and_emits_one_event_each()
    {
        var (t1, t2) = (Guid.NewGuid(), Guid.NewGuid());
        var a = await SeedAsync(t1, Db.Invoice("O-A", 10m, InvoiceStatus.Approved, Today.AddDays(-3)));
        var b = await SeedAsync(t2, Db.Invoice("O-B", 20m, InvoiceStatus.Draft, Today.AddDays(-1)));

        await NewScanner().ScanAsync(default);

        var evtA = (await OverdueEventsFor(a.Id)).Should().ContainSingle().Subject;
        evtA.TenantId.Should().Be(t1);
        evtA.DaysOverdue.Should().Be(3);
        evtA.InvoiceNumber.Should().Be("O-A");
        (await OverdueEventsFor(b.Id)).Should().ContainSingle().Which.TenantId.Should().Be(t2);

        await using var db = fx.Db(t1);
        (await db.Invoices.SingleAsync(i => i.Id == a.Id)).OverdueNotifiedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Ignores_paid_void_and_not_yet_due_invoices()
    {
        var tenant = Guid.NewGuid();
        var paid = await SeedAsync(tenant, Db.Invoice("O-PAID", 1m, InvoiceStatus.Paid, Today.AddDays(-5)));
        var voided = await SeedAsync(tenant, Db.Invoice("O-VOID", 1m, InvoiceStatus.Void, Today.AddDays(-5)));
        var dueToday = await SeedAsync(tenant, Db.Invoice("O-TODAY", 1m, InvoiceStatus.Approved, Today));

        await NewScanner().ScanAsync(default);

        (await OverdueEventsFor(paid.Id)).Should().BeEmpty();
        (await OverdueEventsFor(voided.Id)).Should().BeEmpty();
        (await OverdueEventsFor(dueToday.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task Each_invoice_is_announced_only_once_across_runs()
    {
        var invoice = await SeedAsync(Guid.NewGuid(), Db.Invoice("O-ONCE", 1m, InvoiceStatus.Approved, Today.AddDays(-2)));

        await NewScanner().ScanAsync(default);
        await NewScanner().ScanAsync(default);

        (await OverdueEventsFor(invoice.Id)).Should().ContainSingle();
    }

    [Fact]
    public async Task Concurrent_replicas_do_not_double_announce()
    {
        var invoice = await SeedAsync(Guid.NewGuid(), Db.Invoice("O-RACE", 1m, InvoiceStatus.Approved, Today.AddDays(-2)));

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => NewScanner().ScanAsync(default)));

        (await OverdueEventsFor(invoice.Id)).Should().ContainSingle();
    }
}
