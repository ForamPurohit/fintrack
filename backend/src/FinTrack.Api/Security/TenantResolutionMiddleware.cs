using FinTrack.Infrastructure.Tenancy;

namespace FinTrack.Api.Security;

/// <summary>
/// Reads the tenant_id claim (added by a Keycloak user-attribute mapper) and scopes the request to it.
/// Authenticated requests without a valid tenant are rejected.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, TenantContext tenant)
    {
        if (ctx.User.Identity?.IsAuthenticated == true)
        {
            var claim = ctx.User.FindFirst("tenant_id")?.Value;
            if (!Guid.TryParse(claim, out var tenantId))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { error = "Your account is not assigned to an organization." });
                return;
            }
            tenant.Set(tenantId);
        }
        await next(ctx);
    }
}
