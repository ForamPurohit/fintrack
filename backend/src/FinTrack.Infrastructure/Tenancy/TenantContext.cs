namespace FinTrack.Infrastructure.Tenancy;

public interface ITenantContext
{
    Guid? TenantId { get; }
}

/// <summary>Scoped holder. The API sets it from the JWT; workers set it per message.</summary>
public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }
    public void Set(Guid tenantId) => TenantId = tenantId;
}
