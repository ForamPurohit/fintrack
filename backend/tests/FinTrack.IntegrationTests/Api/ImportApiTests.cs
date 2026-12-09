using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FinTrack.Api.Endpoints;
using FinTrack.Contracts;
using FinTrack.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.IntegrationTests.Api;

[Collection(ApiCollection.Name)]
public class ImportApiTests(FinTrackApiFactory app)
{
    private readonly Guid _tenant = Guid.NewGuid();

    private const string Statement = """
        Date,Description,Amount,Reference,Currency
        2026-10-01,Transfer,565.00,EFT INV-1001,CAD
        2026-10-02,Rent,-1850.00,PAD LANDLORD,CAD
        2026-10-03,e-Transfer,"1,130.00",ETRF INV-1002,CAD
        2026-10-06,Wire,250.00,WIRE 88231,CAD
        2026-10-06,Wire,250.00,WIRE 88231,CAD
        not-a-date,Bad,10.00,X,CAD
        """;

    private static MultipartFormDataContent Upload(string content, string fileName = "statement.csv")
    {
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new MultipartFormDataContent { { file, "file", fileName } };
    }

    [Fact]
    public async Task Imports_credits_skips_debits_and_reports_bad_lines()
    {
        var client = app.ClientFor(_tenant, "bob", Roles.Accountant);

        var response = await client.PostAsync("/api/payments/import", Upload(Statement));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Read<ImportResultDto>();
        result.Imported.Should().Be(4);
        result.Duplicates.Should().Be(0);
        result.DebitsSkipped.Should().Be(1);
        result.Errors.Should().ContainSingle().Which.LineNumber.Should().Be(7);

        await using var db = app.Db(_tenant);
        (await db.Payments.CountAsync()).Should().Be(4);
        (await db.Payments.CountAsync(p => p.ImportFingerprint != null)).Should().Be(4);
        var events = await db.Outbox.Where(o => o.RoutingKey == RoutingKeys.PaymentRecorded).ToListAsync();
        events.Count(e => e.Payload.Contains(_tenant.ToString())).Should().Be(4);
        (await db.AuditEntries.AnyAsync(a => a.Action == "payments.imported:4")).Should().BeTrue();
    }

    [Fact]
    public async Task Reimporting_the_same_file_creates_nothing()
    {
        var client = app.ClientFor(_tenant, "bob", Roles.Accountant);
        await client.PostAsync("/api/payments/import", Upload(Statement));

        var second = await (await client.PostAsync("/api/payments/import", Upload(Statement))).Read<ImportResultDto>();

        second.Imported.Should().Be(0);
        second.Duplicates.Should().Be(4);
        await using var db = app.Db(_tenant);
        (await db.Payments.CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task The_same_statement_can_be_imported_by_different_tenants()
    {
        await app.ClientFor(_tenant, "bob", Roles.Accountant).PostAsync("/api/payments/import", Upload(Statement));

        var other = await (await app.ClientFor(Guid.NewGuid(), "carol", Roles.Admin)
            .PostAsync("/api/payments/import", Upload(Statement))).Read<ImportResultDto>();

        other.Imported.Should().Be(4);
    }

    [Fact]
    public async Task Rejects_non_csv_and_empty_files()
    {
        var client = app.ClientFor(_tenant, "bob", Roles.Accountant);

        (await client.PostAsync("/api/payments/import", Upload(Statement, "statement.xlsx"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsync("/api/payments/import", Upload("", "empty.csv"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Rejects_files_over_two_megabytes()
    {
        var big = "date,amount,reference\n" + new string('x', 2 * 1024 * 1024 + 10);
        var response = await app.ClientFor(_tenant, "bob", Roles.Accountant).PostAsync("/api/payments/import", Upload(big));
        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task Viewers_cannot_import()
    {
        (await app.ClientFor(_tenant, "vic", Roles.Viewer).PostAsync("/api/payments/import", Upload(Statement)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
