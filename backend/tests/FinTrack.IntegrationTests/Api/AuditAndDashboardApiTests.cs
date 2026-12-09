using System.Net;
using System.Net.Http.Json;
using FinTrack.Api.Endpoints;
using FinTrack.Infrastructure.Domain;
using FinTrack.IntegrationTests.Support;

namespace FinTrack.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public class AuditAndDashboardApiTests(FinTrackApiFactory app)
{
    private readonly Guid _tenant = Guid.NewGuid();
    private HttpClient Admin => app.ClientFor(_tenant, "alice", Roles.Admin);
    private HttpClient Accountant => app.ClientFor(_tenant, "bob", Roles.Accountant);

    private static object Invoice(string number) => new
    {
        invoiceNumber = number, vendorName = "V", province = "ON", subtotal = 10, dueDate = "2030-01-01", currency = "CAD",
    };

    [Fact]
    public async Task Audit_log_records_actions_newest_first_and_filters()
    {
        await Accountant.PostAsJsonAsync("/api/invoices", Invoice("A-1"));
        await Admin.PostAsJsonAsync("/api/invoices", Invoice("A-2"));
        await Accountant.PostAsJsonAsync("/api/payments", new { amount = 5, receivedOn = "2026-10-01" });

        var all = await Admin.GetFromJsonAsync<List<AuditEntryDto>>("/api/audit", FinTrackApiFactory.Json);
        all!.Select(a => a.Action).Should().Equal("payment.recorded", "invoice.created", "invoice.created");
        all.Should().BeInDescendingOrder(a => a.At);

        var bobs = await Admin.GetFromJsonAsync<List<AuditEntryDto>>("/api/audit?actor=bob", FinTrackApiFactory.Json);
        bobs.Should().HaveCount(2).And.OnlyContain(a => a.Actor == "bob");

        var invoices = await Admin.GetFromJsonAsync<List<AuditEntryDto>>("/api/audit?action=invoice.", FinTrackApiFactory.Json);
        invoices.Should().HaveCount(2);

        var older = await Admin.GetFromJsonAsync<List<AuditEntryDto>>(
            $"/api/audit?before={Uri.EscapeDataString(all[0].At.ToString("O"))}", FinTrackApiFactory.Json);
        older.Should().HaveCount(2);

        var limited = await Admin.GetFromJsonAsync<List<AuditEntryDto>>("/api/audit?take=1", FinTrackApiFactory.Json);
        limited.Should().ContainSingle();
    }

    [Fact]
    public async Task Audit_log_is_admin_only_and_tenant_scoped()
    {
        await Admin.PostAsJsonAsync("/api/invoices", Invoice("A-3"));

        (await Accountant.GetAsync("/api/audit")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var otherTenant = await app.ClientFor(Guid.NewGuid(), "carol", Roles.Admin)
            .GetFromJsonAsync<List<AuditEntryDto>>("/api/audit", FinTrackApiFactory.Json);
        otherTenant.Should().BeEmpty();
    }

    [Fact]
    public async Task Dashboard_summarises_open_overdue_review_and_paid_this_month()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await using (var db = app.Db(_tenant))
        {
            db.Invoices.AddRange(
                Db.Invoice("D-OPEN", 100m, InvoiceStatus.Draft, today.AddDays(10)),
                Db.Invoice("D-LATE", 50m, InvoiceStatus.Approved, today.AddDays(-3)),
                Db.Invoice("D-PAID", 999m, InvoiceStatus.Paid, today.AddDays(-30)));
            db.Payments.AddRange(
                Db.Payment(20m, status: PaymentStatus.NeedsReview),
                Db.Payment(70m, status: PaymentStatus.Matched, receivedOn: today),
                Db.Payment(30m, status: PaymentStatus.Matched, receivedOn: today.AddMonths(-2)));
            await db.SaveChangesAsync();
        }

        var dash = await app.ClientFor(_tenant, "vic", Roles.Viewer).GetFromJsonAsync<DashboardDto>("/api/dashboard", FinTrackApiFactory.Json);

        dash.Should().BeEquivalentTo(new DashboardDto(
            OpenInvoices: 2, OpenAmount: 150m, OverdueInvoices: 1, PaymentsNeedingReview: 1, PaidThisMonth: 70m));
    }

    [Fact]
    public async Task Empty_tenant_dashboard_is_all_zeros()
    {
        var dash = await Admin.GetFromJsonAsync<DashboardDto>("/api/dashboard", FinTrackApiFactory.Json);
        dash.Should().BeEquivalentTo(new DashboardDto(0, 0m, 0, 0, 0m));
    }
}
