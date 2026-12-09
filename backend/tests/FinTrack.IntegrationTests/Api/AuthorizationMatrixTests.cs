using System.Net;
using FinTrack.IntegrationTests.Support;

namespace FinTrack.IntegrationTests.Api;

/// <summary>One table of who may call what. A regression in any policy shows up as a single failing row.</summary>
[Collection(ApiCollection.Name)]
public class AuthorizationMatrixTests(FinTrackApiFactory app)
{
    private static readonly Guid Tenant = Guid.NewGuid();

    public static TheoryData<string, string, string, bool> Matrix => new()
    {
        // method, url, role, allowed
        { "GET", "/api/invoices", Roles.Viewer, true },
        { "GET", "/api/payments", Roles.Viewer, true },
        { "GET", "/api/dashboard", Roles.Viewer, true },
        { "GET", "/api/invoices/export", Roles.Viewer, true },
        { "GET", "/api/invoices/tax-preview?subtotal=1&province=ON", Roles.Viewer, true },
        { "GET", "/api/audit", Roles.Viewer, false },
        { "GET", "/api/audit", Roles.Accountant, false },
        { "GET", "/api/audit", Roles.Admin, true },
        { "POST", "/api/invoices", Roles.Viewer, false },
        { "POST", "/api/payments", Roles.Viewer, false },
        { "POST", "/api/payments/import", Roles.Viewer, false },
        { "POST", "/api/invoices/00000000-0000-0000-0000-000000000001/approve", Roles.Accountant, false },
        { "POST", "/api/payments/00000000-0000-0000-0000-000000000001/resolve", Roles.Accountant, false },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Role_policies_are_enforced(string method, string url, string role, bool allowed)
    {
        var client = app.ClientFor(Tenant, "user", role);
        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        if (allowed) response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden).And.NotBe(HttpStatusCode.Unauthorized);
        else response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("GET", "/api/invoices")]
    [InlineData("GET", "/api/dashboard")]
    [InlineData("GET", "/api/audit")]
    [InlineData("POST", "/api/payments")]
    [InlineData("POST", "/api/payments/import")]
    public async Task Anonymous_callers_get_401(string method, string url)
    {
        var response = await app.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url));
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
