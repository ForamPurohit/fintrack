using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.IntegrationTests.Support;

public static class Db
{
    /// <summary>A DbContext scoped to one tenant, or to none (sees nothing tenant-owned unless filters are ignored).</summary>
    public static FinTrackDbContext Create(string connectionString, Guid? tenant = null)
    {
        var ctx = new TenantContext();
        if (tenant is { } id) ctx.Set(id);
        return new FinTrackDbContext(new DbContextOptionsBuilder<FinTrackDbContext>().UseNpgsql(connectionString).Options, ctx);
    }

    public static Invoice Invoice(string number, decimal total, InvoiceStatus status = InvoiceStatus.Approved,
        DateOnly? due = null, string currency = "CAD") => new()
    {
        Id = Guid.NewGuid(), InvoiceNumber = number, VendorName = "Vendor " + number, Province = Province.ON,
        Currency = currency, Subtotal = total, Total = total, Status = status,
        DueDate = due ?? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)),
    };

    public static Payment Payment(decimal amount, string? reference = null, PaymentStatus status = PaymentStatus.Unmatched,
        DateOnly? receivedOn = null) => new()
    {
        Id = Guid.NewGuid(), Amount = amount, Reference = reference, Status = status,
        ReceivedOn = receivedOn ?? DateOnly.FromDateTime(DateTime.UtcNow),
    };
}

public static class Eventually
{
    /// <summary>Polls until the assertion passes; used for asynchronous message processing.</summary>
    public static async Task Assert(Func<Task<bool>> condition, string because, int timeoutSeconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(250);
        }
        throw new TimeoutException($"Timed out after {timeoutSeconds}s waiting until {because}.");
    }
}
