using System.Net;
using System.Net.Http.Json;
using FinTrack.Api.Endpoints;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Domain;
using FinTrack.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public class InvoiceApiTests(FinTrackApiFactory app)
{
    private readonly Guid _tenant = Guid.NewGuid();
    private HttpClient Admin => app.ClientFor(_tenant, "alice", Roles.Admin);
    private HttpClient Accountant => app.ClientFor(_tenant, "bob", Roles.Accountant);
    private HttpClient Viewer => app.ClientFor(_tenant, "vic", Roles.Viewer);

    private static object NewInvoice(string number = "INV-1", decimal subtotal = 500m, string province = "ON", string currency = "CAD") => new
    {
        invoiceNumber = number, vendorName = "Northern Supply", province, subtotal,
        dueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), currency,
    };

    [Fact]
    public async Task Creating_an_invoice_calculates_tax_audits_and_writes_an_outbox_event()
    {
        var response = await Accountant.PostAsJsonAsync("/api/invoices", NewInvoice(subtotal: 500m));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var invoice = await response.Read<InvoiceDto>();
        invoice.Hst.Should().Be(65m);
        invoice.Total.Should().Be(565m);
        invoice.Status.Should().Be("Draft");
        response.Headers.Location!.ToString().Should().Be($"/api/invoices/{invoice.Id}");

        await using var db = app.Db(_tenant);
        (await db.AuditEntries.SingleAsync(a => a.EntityId == invoice.Id)).Should()
            .BeEquivalentTo(new { Actor = "bob", Action = "invoice.created" }, o => o.ExcludingMissingMembers());

        var outbox = await db.Outbox.Where(o => o.RoutingKey == RoutingKeys.InvoiceCreated).ToListAsync();
        outbox.Should().Contain(o => o.Payload.Contains(invoice.Id.ToString()) && o.PublishedAt == null);
    }

    [Fact]
    public async Task Invoice_numbers_are_unique_per_tenant_but_may_repeat_across_tenants()
    {
        (await Accountant.PostAsJsonAsync("/api/invoices", NewInvoice("INV-DUP"))).StatusCode.Should().Be(HttpStatusCode.Created);
        (await Accountant.PostAsJsonAsync("/api/invoices", NewInvoice("INV-DUP"))).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var otherTenant = app.ClientFor(Guid.NewGuid(), "carol", Roles.Admin);
        (await otherTenant.PostAsJsonAsync("/api/invoices", NewInvoice("INV-DUP"))).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData("", "Vendor", 100, "CAD", "InvoiceNumber")]
    [InlineData("INV-V1", "", 100, "CAD", "VendorName")]
    [InlineData("INV-V2", "Vendor", 0, "CAD", "Subtotal")]
    [InlineData("INV-V3", "Vendor", 100, "EUR", "Currency")]
    public async Task Invalid_invoices_are_rejected_with_field_errors(string number, string vendor, int subtotal, string currency, string field)
    {
        var body = new { invoiceNumber = number, vendorName = vendor, province = "ON", subtotal, dueDate = "2026-12-01", currency };

        var response = await Accountant.PostAsJsonAsync("/api/invoices", body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain(field);
    }

    [Fact]
    public async Task Tenants_cannot_see_each_others_invoices()
    {
        var created = await (await Accountant.PostAsJsonAsync("/api/invoices", NewInvoice("INV-PRIVATE"))).Read<InvoiceDto>();
        var stranger = app.ClientFor(Guid.NewGuid(), "mallory", Roles.Admin);

        (await stranger.GetAsync($"/api/invoices/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.GetFromJsonAsync<List<InvoiceDto>>("/api/invoices", FinTrackApiFactory.Json))!
            .Should().NotContain(i => i.Id == created.Id);
        (await Viewer.GetAsync($"/api/invoices/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Lists_can_be_filtered_by_status_and_paged()
    {
        for (var i = 0; i < 3; i++) await Accountant.PostAsJsonAsync("/api/invoices", NewInvoice($"INV-P{i}"));
        var toApprove = (await Admin.GetFromJsonAsync<List<InvoiceDto>>("/api/invoices", FinTrackApiFactory.Json))!.First();
        await Admin.PostAsync($"/api/invoices/{toApprove.Id}/approve", null);

        var approved = await Viewer.GetFromJsonAsync<List<InvoiceDto>>("/api/invoices?status=Approved", FinTrackApiFactory.Json);
        approved.Should().ContainSingle().Which.Id.Should().Be(toApprove.Id);

        var page = await Viewer.GetFromJsonAsync<List<InvoiceDto>>("/api/invoices?page=2&pageSize=2", FinTrackApiFactory.Json);
        page.Should().ContainSingle();
    }

    [Fact]
    public async Task Only_admins_approve_and_only_drafts_can_be_approved()
    {
        var invoice = await (await Accountant.PostAsJsonAsync("/api/invoices", NewInvoice("INV-APP"))).Read<InvoiceDto>();

        (await Accountant.PostAsync($"/api/invoices/{invoice.Id}/approve", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var approved = await Admin.PostAsync($"/api/invoices/{invoice.Id}/approve", null);
        approved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await approved.Read<InvoiceDto>()).Status.Should().Be("Approved");

        (await Admin.PostAsync($"/api/invoices/{invoice.Id}/approve", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Admin.PostAsync($"/api/invoices/{Guid.NewGuid()}/approve", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Viewers_cannot_create_invoices()
    {
        (await Viewer.PostAsJsonAsync("/api/invoices", NewInvoice("INV-NO"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Anonymous_requests_are_rejected()
    {
        (await app.CreateClient().GetAsync("/api/invoices")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Users_without_a_tenant_claim_are_forbidden()
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "orphan");
        client.DefaultRequestHeaders.Add("X-Test-Roles", Roles.Admin);

        var response = await client.GetAsync("/api/invoices");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync()).Should().Contain("not assigned to an organization");
    }

    [Theory]
    [InlineData("ON", 113)]
    [InlineData("QC", 114.98)]
    [InlineData("AB", 105)]
    public async Task Tax_preview_matches_the_calculator(string province, double expectedTotal)
    {
        var preview = await Viewer.GetFromJsonAsync<Dictionary<string, decimal>>(
            $"/api/invoices/tax-preview?subtotal=100&province={province}", FinTrackApiFactory.Json);

        preview!["total"].Should().Be((decimal)expectedTotal);
    }

    [Fact]
    public async Task Csv_export_contains_only_this_tenants_invoices()
    {
        await Accountant.PostAsJsonAsync("/api/invoices", NewInvoice("INV-CSV-1", 100m));
        await Accountant.PostAsJsonAsync("/api/invoices", NewInvoice("=EVIL()", 200m));
        await app.ClientFor(Guid.NewGuid(), "x", Roles.Admin).PostAsJsonAsync("/api/invoices", NewInvoice("INV-OTHER-TENANT"));

        var response = await Viewer.GetAsync("/api/invoices/export");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        response.Content.Headers.ContentDisposition!.FileName.Should().StartWith("\"invoices-");
        var lines = (await response.Content.ReadAsStringAsync()).TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().StartWith("Invoice number,Vendor");
        lines.Should().HaveCount(3);
        lines.Should().Contain(l => l.StartsWith("INV-CSV-1,Northern Supply,ON,CAD,100.00,0.00,0.00,13.00,113.00"));
        lines.Should().Contain(l => l.StartsWith("'=EVIL()"));
        lines.Should().NotContain(l => l.Contains("INV-OTHER-TENANT"));
    }

    [Fact]
    public async Task Health_endpoint_reports_healthy()
    {
        var response = await app.CreateClient().GetAsync("/health");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Healthy");
    }
}
