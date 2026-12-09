using System.Security.Claims;
using FinTrack.Api.Security;
using FinTrack.Contracts;
using FinTrack.Infrastructure.Data;
using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Import;
using FinTrack.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FinTrack.Api.Endpoints;

public sealed record ImportResultDto(int Imported, int Duplicates, int DebitsSkipped, IReadOnlyList<StatementError> Errors);

public static class ImportEndpoints
{
    private const long MaxFileBytes = 2 * 1024 * 1024;

    public static RouteGroupBuilder MapImports(this RouteGroupBuilder api)
    {
        // Bank statement CSV -> payments. Each new credit emits payment.recorded, so imported
        // payments flow through exactly the same reconciliation pipeline as manually recorded ones.
        api.MapPost("/payments/import", async (IFormFile file, FinTrackDbContext db, ITenantContext tenant, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (file.Length == 0) return Results.Problem("The file is empty.", statusCode: 400);
            if (file.Length > MaxFileBytes) return Results.Problem("Files up to 2 MB can be imported. Split larger statements.", statusCode: 413);
            if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                return Results.Problem("Upload a .csv bank statement export.", statusCode: 400);

            ParsedStatement parsed;
            using (var reader = new StreamReader(file.OpenReadStream()))
                parsed = BankStatementParser.Parse(reader);

            var fingerprints = parsed.Credits.Select(c => c.Fingerprint).ToList();
            var existing = (await db.Payments
                    .Where(p => p.ImportFingerprint != null && fingerprints.Contains(p.ImportFingerprint))
                    .Select(p => p.ImportFingerprint!)
                    .ToListAsync(ct))
                .ToHashSet();

            var imported = 0;
            foreach (var line in parsed.Credits.Where(c => !existing.Contains(c.Fingerprint)))
            {
                var payment = new Payment
                {
                    Id = Guid.NewGuid(), Amount = line.Amount, Currency = line.Currency,
                    Reference = line.Reference, ReceivedOn = line.Date, ImportFingerprint = line.Fingerprint,
                };
                db.Payments.Add(payment);

                var msgId = Guid.NewGuid();
                db.Enqueue(RoutingKeys.PaymentRecorded, msgId, new PaymentRecorded(
                    msgId, tenant.TenantId!.Value, payment.Id, payment.Amount, payment.Currency, payment.Reference, DateTimeOffset.UtcNow));
                imported++;
            }

            if (imported > 0)
            {
                db.Audit(user.Actor(), $"payments.imported:{imported}", "BankStatement", Guid.NewGuid());
                await db.SaveChangesAsync(ct);
            }

            return Results.Ok(new ImportResultDto(imported, parsed.Credits.Count - imported, parsed.DebitsSkipped, parsed.Errors));
        })
        .DisableAntiforgery()   // JWT bearer API, no cookies: antiforgery tokens don't apply
        .RequireAuthorization(Policies.CanWrite)
        .WithTags("Payments");

        return api;
    }
}
