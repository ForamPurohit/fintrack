using System.Text.Json;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.Infrastructure.Data;

public class FinTrackDbContext : DbContext
{
    private readonly ITenantContext _tenant;

    public FinTrackDbContext(DbContextOptions<FinTrackDbContext> options, ITenantContext tenant)
        : base(options) => _tenant = tenant;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    // Evaluated per query, so one compiled model serves every tenant.
    private Guid? CurrentTenantId => _tenant.TenantId;

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Tenant>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.HomeProvince).HasConversion<string>().HasMaxLength(2);
            e.Property(x => x.BillingEmail).HasMaxLength(320);
        });

        b.Entity<Invoice>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.InvoiceNumber }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.HasIndex(x => new { x.DueDate, x.OverdueNotifiedAt });
            e.Property(x => x.InvoiceNumber).HasMaxLength(50);
            e.Property(x => x.VendorName).HasMaxLength(200);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Province).HasConversion<string>().HasMaxLength(2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Subtotal).HasPrecision(18, 2);
            e.Property(x => x.Gst).HasPrecision(18, 2);
            e.Property(x => x.Pst).HasPrecision(18, 2);
            e.Property(x => x.Hst).HasPrecision(18, 2);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });

        b.Entity<Payment>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Reference).HasMaxLength(200);
            e.Property(x => x.ImportFingerprint).HasMaxLength(64);
            e.HasIndex(x => new { x.TenantId, x.ImportFingerprint }).IsUnique().HasFilter("\"ImportFingerprint\" IS NOT NULL");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });

        b.Entity<AuditEntry>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.At });
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox_messages");
            e.HasIndex(x => x.PublishedAt);
            e.Property(x => x.Payload).HasColumnType("jsonb");
        });

        b.Entity<ProcessedMessage>(e =>
        {
            e.ToTable("processed_messages");
            e.HasKey(x => new { x.MessageId, x.Consumer });
        });
    }

    /// <summary>Stages an integration event in the outbox, committed atomically with the business change.</summary>
    public void Enqueue<T>(string routingKey, Guid messageId, T message) =>
        Outbox.Add(new OutboxMessage
        {
            Id = messageId,
            RoutingKey = routingKey,
            Payload = JsonSerializer.Serialize(message),
        });

    public void Audit(string actor, string action, string entityType, Guid entityId)
    {
        if (CurrentTenantId is not { } tenantId) return;
        AuditEntries.Add(new AuditEntry
        {
            TenantId = tenantId, Actor = actor, Action = action,
            EntityType = entityType, EntityId = entityId,
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        // Stamp the tenant on new rows and refuse writes that cross tenants.
        foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State == EntityState.Added && entry.Entity.TenantId == Guid.Empty && CurrentTenantId is { } t)
                entry.Entity.TenantId = t;

            if (entry.State is EntityState.Added or EntityState.Modified
                && CurrentTenantId is { } current && entry.Entity.TenantId != current)
                throw new InvalidOperationException("Cross-tenant write blocked.");
        }
        return base.SaveChangesAsync(ct);
    }
}
