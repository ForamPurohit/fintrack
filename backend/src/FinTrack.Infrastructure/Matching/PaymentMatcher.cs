using FinTrack.Infrastructure.Domain;

namespace FinTrack.Infrastructure.Matching;

public enum MatchOutcome { Matched, NeedsReview }

public sealed record MatchResult(MatchOutcome Outcome, Invoice? Invoice, string? Reason);

/// <summary>
/// Pure matching rules with no I/O, so they are easy to unit test.
/// 1. Reference contains exactly one open invoice number and the amount equals its total: match.
/// 2. Otherwise, exactly one open invoice with the same amount and currency: match.
/// 3. Anything else goes to the human review queue.
/// </summary>
public static class PaymentMatcher
{
    public static MatchResult Match(Payment payment, IReadOnlyCollection<Invoice> openInvoices)
    {
        var sameCurrency = openInvoices
            .Where(i => string.Equals(i.Currency, payment.Currency, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (!string.IsNullOrWhiteSpace(payment.Reference))
        {
            var byReference = sameCurrency
                .Where(i => payment.Reference.Contains(i.InvoiceNumber, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (byReference.Count == 1)
            {
                var inv = byReference[0];
                return inv.Total == payment.Amount
                    ? new MatchResult(MatchOutcome.Matched, inv, null)
                    : new MatchResult(MatchOutcome.NeedsReview, inv,
                        $"Reference matches {inv.InvoiceNumber} but amount {payment.Amount} differs from total {inv.Total}.");
            }
        }

        var byAmount = sameCurrency.Where(i => i.Total == payment.Amount).ToList();
        return byAmount.Count switch
        {
            1 => new MatchResult(MatchOutcome.Matched, byAmount[0], null),
            0 => new MatchResult(MatchOutcome.NeedsReview, null, "No open invoice with this amount."),
            _ => new MatchResult(MatchOutcome.NeedsReview, null, $"{byAmount.Count} open invoices share this amount."),
        };
    }
}
