using System.Globalization;
using System.Net;
using FinTrack.Contracts;

namespace FinTrack.Notifications;

/// <summary>Plain, readable emails. Pure functions, so wording is easy to test and review.</summary>
public static class EmailTemplates
{
    // Invariant formatting keeps output identical on slim containers that run without ICU culture data.
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static (string Subject, string Text, string Html) PaymentReconciled(PaymentReconciled e)
    {
        var amount = Money(e.Amount, e.Currency);
        if (e.Outcome == "Matched")
        {
            var text = $"A payment of {amount} was matched to invoice {e.InvoiceNumber}, which is now marked as paid.";
            return ($"Payment matched to {e.InvoiceNumber}", text, Wrap("Payment matched", text));
        }

        var review = $"A payment of {amount} could not be matched automatically. Reason: {e.Reason ?? "not specified"} " +
                     "Open the Payments page in FinTrack to match it by hand.";
        return ($"Payment of {amount} needs review", review, Wrap("Payment needs review", review));
    }

    public static (string Subject, string Text, string Html) InvoiceOverdue(InvoiceOverdue e)
    {
        var days = e.DaysOverdue == 1 ? "1 day" : $"{e.DaysOverdue} days";
        var text = $"Invoice {e.InvoiceNumber} from {e.VendorName} for {Money(e.Total, e.Currency)} " +
                   $"was due on {e.DueDate.ToString("MMMM d, yyyy", Inv)} and is now {days} overdue.";
        return ($"Invoice {e.InvoiceNumber} is {days} overdue", text, Wrap("Invoice overdue", text));
    }

    private static string Money(decimal amount, string currency) =>
        currency == "CAD" ? $"${amount.ToString("N2", Inv)}" : $"{amount.ToString("N2", Inv)} {currency}";

    private static string Wrap(string heading, string body) =>
        $"""
        <div style="font-family:Arial,sans-serif;max-width:560px;color:#1c2b3a">
          <h2 style="font-weight:500">{WebUtility.HtmlEncode(heading)}</h2>
          <p style="font-size:15px;line-height:1.5">{WebUtility.HtmlEncode(body)}</p>
          <p style="font-size:12px;color:#4a5a6a">You are receiving this because you are the billing contact for this FinTrack account.</p>
        </div>
        """;
}
