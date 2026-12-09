using System.Net;
using System.Net.Http.Json;
using FinTrack.Api.Endpoints;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Domain;
using FinTrack.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public class PaymentApiTests(FinTrackApiFactory app)
{
    private readonly Guid _tenant = Guid.NewGuid();
    private HttpClient Admin => app.ClientFor(_tenant, "alice", Roles.Admin);
    private HttpClient Accountant => app.ClientFor(_tenant, "bob", Roles.Accountant);
    private HttpClient Viewer => app.ClientFor(_tenant, "vic", Roles.Viewer);

    private async Task<(Invoice Invoice, Payment Payment)> SeedAsync(
        InvoiceStatus invoiceStatus = InvoiceStatus.Approved, PaymentStatus paymentStatus = PaymentStatus.NeedsReview)
    {
        await using var db = app.Db(_tenant);
        var invoice = Db.Invoice($"INV-{Guid.NewGuid():N}"[..12], 100m, invoiceStatus);
        var payment = Db.Payment(100m, "no ref", paymentStatus);
        db.AddRange(invoice, payment);
        await db.SaveChangesAsync();
        return (invoice, payment);
    }

    [Fact]
    public async Task Recording_a_payment_is_accepted_and_queued_for_reconciliation()
    {
        var response = await Accountant.PostAsJsonAsync("/api/payments",
            new { amount = 113.004m, receivedOn = "2026-10-20", reference = "  EFT INV-1  ", currency = "CAD" });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var payment = await response.Read<PaymentDto>();
        payment.Amount.Should().Be(113.00m);
        payment.Reference.Should().Be("EFT INV-1");
        payment.Status.Should().Be("Unmatched");

        await using var db = app.Db(_tenant);
        var outbox = await db.Outbox.Where(o => o.RoutingKey == RoutingKeys.PaymentRecorded).ToListAsync();
        outbox.Should().Contain(o => o.Payload.Contains(payment.Id.ToString()));
    }

    [Theory]
    [InlineData(0, "CAD")]
    [InlineData(-5, "CAD")]
    [InlineData(10, "GBP")]
    public async Task Invalid_payments_are_rejected(int amount, string currency)
    {
        var response = await Accountant.PostAsJsonAsync("/api/payments", new { amount, receivedOn = "2026-10-20", currency });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Viewers_cannot_record_payments()
    {
        (await Viewer.PostAsJsonAsync("/api/payments", new { amount = 10, receivedOn = "2026-10-20" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Payments_can_be_filtered_by_status()
    {
        var (_, review) = await SeedAsync(paymentStatus: PaymentStatus.NeedsReview);
        await SeedAsync(paymentStatus: PaymentStatus.Matched);

        var list = await Viewer.GetFromJsonAsync<List<PaymentDto>>("/api/payments?status=NeedsReview", FinTrackApiFactory.Json);

        list.Should().ContainSingle().Which.Id.Should().Be(review.Id);
    }

    [Fact]
    public async Task Admin_can_resolve_a_payment_in_review()
    {
        var (invoice, payment) = await SeedAsync();

        var response = await Admin.PostAsJsonAsync($"/api/payments/{payment.Id}/resolve", new { invoiceId = invoice.Id });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Read<PaymentDto>()).Status.Should().Be("Matched");

        await using var db = app.Db(_tenant);
        var paid = await db.Invoices.SingleAsync(i => i.Id == invoice.Id);
        paid.Status.Should().Be(InvoiceStatus.Paid);
        paid.PaidByPaymentId.Should().Be(payment.Id);
        (await db.AuditEntries.AnyAsync(a => a.Action == "payment.resolved_manually" && a.EntityId == payment.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task Resolving_is_admin_only()
    {
        var (invoice, payment) = await SeedAsync();
        (await Accountant.PostAsJsonAsync($"/api/payments/{payment.Id}/resolve", new { invoiceId = invoice.Id }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Cannot_resolve_already_matched_payments_or_paid_invoices()
    {
        var (invoice, matched) = await SeedAsync(paymentStatus: PaymentStatus.Matched);
        (await Admin.PostAsJsonAsync($"/api/payments/{matched.Id}/resolve", new { invoiceId = invoice.Id }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        var (paidInvoice, open) = await SeedAsync(invoiceStatus: InvoiceStatus.Paid);
        (await Admin.PostAsJsonAsync($"/api/payments/{open.Id}/resolve", new { invoiceId = paidInvoice.Id }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Cannot_resolve_against_another_tenants_invoice()
    {
        var (_, payment) = await SeedAsync();
        await using var other = app.Db(Guid.NewGuid());
        var foreign = Db.Invoice("INV-FOREIGN", 100m);
        other.Invoices.Add(foreign);
        await other.SaveChangesAsync();

        (await Admin.PostAsJsonAsync($"/api/payments/{payment.Id}/resolve", new { invoiceId = foreign.Id }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Admin.PostAsJsonAsync($"/api/payments/{Guid.NewGuid()}/resolve", new { invoiceId = foreign.Id }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
