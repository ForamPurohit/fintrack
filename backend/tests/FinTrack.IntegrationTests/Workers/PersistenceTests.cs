using FinTrack.Infrastructure.Domain;
using FinTrack.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FinTrack.IntegrationTests.Workers;

/// <summary>Multi-tenancy and outbox guarantees enforced by FinTrackDbContext against real PostgreSQL.</summary>
[Collection(WorkerCollection.Name)]
public class PersistenceTests(WorkerFixture fx)
{
    [Fact]
    public async Task Query_filters_hide_other_tenants_rows()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        await using (var db = fx.Db(a)) { db.Invoices.Add(Db.Invoice("T-A", 1m)); await db.SaveChangesAsync(); }
        await using (var db = fx.Db(b)) { db.Invoices.Add(Db.Invoice("T-B", 1m)); await db.SaveChangesAsync(); }

        await using var asA = fx.Db(a);
        (await asA.Invoices.Select(i => i.InvoiceNumber).ToListAsync()).Should().Equal("T-A");
        (await asA.Invoices.IgnoreQueryFilters().CountAsync(i => i.TenantId == b)).Should().Be(1);
    }

    [Fact]
    public async Task New_rows_are_stamped_with_the_current_tenant()
    {
        var tenant = Guid.NewGuid();
        await using var db = fx.Db(tenant);
        var invoice = Db.Invoice("T-STAMP", 1m);

        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        invoice.TenantId.Should().Be(tenant);
    }

    [Fact]
    public async Task Writing_another_tenants_row_is_blocked()
    {
        await using var db = fx.Db(Guid.NewGuid());
        var foreign = Db.Invoice("T-FOREIGN", 1m);
        foreign.TenantId = Guid.NewGuid();
        db.Invoices.Add(foreign);

        var act = () => db.SaveChangesAsync();

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Cross-tenant write blocked.");
    }

    [Fact]
    public async Task Enqueue_serialises_the_event_into_the_outbox()
    {
        var id = Guid.NewGuid();
        await using (var db = fx.Db(Guid.NewGuid()))
        {
            db.Enqueue("test.event", id, new { Hello = "world" });
            await db.SaveChangesAsync();
        }

        await using var read = fx.Db();
        var row = await read.Outbox.SingleAsync(o => o.Id == id);
        row.RoutingKey.Should().Be("test.event");
        row.Payload.Should().Contain("\"Hello\"").And.Contain("world");
        row.PublishedAt.Should().BeNull();
    }

    [Fact]
    public async Task Audit_requires_a_tenant()
    {
        await using var db = fx.Db();
        db.Audit("system", "noop", "X", Guid.NewGuid());
        db.ChangeTracker.Entries<AuditEntry>().Should().BeEmpty();
    }

    [Fact]
    public async Task Import_fingerprints_are_unique_per_tenant_only()
    {
        var tenant = Guid.NewGuid();
        await using (var db = fx.Db(tenant))
        {
            var p = Db.Payment(1m); p.ImportFingerprint = "fp-1";
            db.Payments.Add(p);
            await db.SaveChangesAsync();
        }

        await using (var other = fx.Db(Guid.NewGuid()))
        {
            var p = Db.Payment(1m); p.ImportFingerprint = "fp-1";
            other.Payments.Add(p);
            await other.Invoking(o => o.SaveChangesAsync()).Should().NotThrowAsync();
        }

        await using var same = fx.Db(tenant);
        var dup = Db.Payment(1m); dup.ImportFingerprint = "fp-1";
        same.Payments.Add(dup);
        (await same.Invoking(o => o.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
    }
}
