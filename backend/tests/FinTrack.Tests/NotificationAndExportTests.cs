using FinTrack.Api.Endpoints;
using FinTrack.Contracts;
using FinTrack.Notifications;
using FluentAssertions;
using Xunit;

namespace FinTrack.Tests;

public class NotificationAndExportTests
{
    [Fact]
    public void Matched_payment_email_names_the_invoice()
    {
        var e = new PaymentReconciled(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Matched",
            DateTimeOffset.UtcNow, 565m, "CAD", "INV-1001");

        var (subject, text, _) = EmailTemplates.PaymentReconciled(e);

        subject.Should().Contain("INV-1001");
        text.Should().Contain("$565.00");
    }

    [Fact]
    public void Overdue_email_states_days_late()
    {
        var e = new InvoiceOverdue(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "INV-7", "Northern Supply",
            113m, "CAD", new DateOnly(2026, 10, 1), 3, DateTimeOffset.UtcNow);

        EmailTemplates.InvoiceOverdue(e).Subject.Should().Be("Invoice INV-7 is 3 days overdue");
    }

    [Theory]
    [InlineData("Acme", "Acme")]
    [InlineData("Smith, Jones & Co", "\"Smith, Jones & Co\"")]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    public void Csv_cells_are_quoted_and_formula_safe(string input, string expected)
    {
        ReportingEndpoints.Csv(input).Should().Be(expected);
    }

    [Fact]
    public void Usd_amounts_show_the_currency_code()
    {
        var e = new PaymentReconciled(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Matched",
            DateTimeOffset.UtcNow, 1234.5m, "USD", "INV-9");
        EmailTemplates.PaymentReconciled(e).Text.Should().Contain("1,234.50 USD");
    }

    [Fact]
    public void Html_body_escapes_user_supplied_text()
    {
        var e = new InvoiceOverdue(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "INV-1", "<script>alert(1)</script>",
            1m, "CAD", new DateOnly(2026, 10, 1), 2, DateTimeOffset.UtcNow);

        var html = EmailTemplates.InvoiceOverdue(e).Html;

        html.Should().NotContain("<script>").And.Contain("&lt;script&gt;");
    }

    [Fact]
    public void Review_email_without_reason_still_reads_well()
    {
        var e = new PaymentReconciled(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, "NeedsReview", DateTimeOffset.UtcNow, 10m);
        EmailTemplates.PaymentReconciled(e).Text.Should().Contain("Reason: not specified");
    }

    [Fact]
    public void Needs_review_email_includes_reason_and_next_step()
    {
        var e = new PaymentReconciled(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, "NeedsReview",
            DateTimeOffset.UtcNow, 250m, "CAD", null, "2 open invoices share this amount.");

        var (subject, text, html) = EmailTemplates.PaymentReconciled(e);

        subject.Should().Be("Payment of $250.00 needs review");
        text.Should().Contain("2 open invoices share this amount.").And.Contain("Payments page");
        html.Should().Contain("Payment needs review");
    }

    [Fact]
    public void Usd_amounts_show_the_currency_code()
    {
        var e = new PaymentReconciled(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Matched",
            DateTimeOffset.UtcNow, 1234.5m, "USD", "INV-9");

        EmailTemplates.PaymentReconciled(e).Text.Should().Contain("1,234.50 USD");
    }

    [Fact]
    public void Overdue_email_uses_singular_for_one_day()
    {
        var e = new InvoiceOverdue(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "INV-8", "Vendor",
            10m, "CAD", new DateOnly(2026, 10, 1), 1, DateTimeOffset.UtcNow);

        var (subject, text, _) = EmailTemplates.InvoiceOverdue(e);
        subject.Should().EndWith("1 day overdue");
        text.Should().Contain("October 1, 2026");
    }

    [Fact]
    public void Html_body_escapes_user_supplied_text()
    {
        var e = new InvoiceOverdue(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "INV-<b>", "<script>x</script>",
            10m, "CAD", new DateOnly(2026, 10, 1), 2, DateTimeOffset.UtcNow);

        EmailTemplates.InvoiceOverdue(e).Html.Should().NotContain("<script>").And.Contain("&lt;script&gt;");
    }

    [Theory]
    [InlineData("+1 555", "'+1 555")]
    [InlineData("-5", "'-5")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("line\nbreak", "\"line\nbreak\"")]
    [InlineData("", "")]
    public void Csv_escapes_formulas_and_line_breaks(string input, string expected)
    {
        ReportingEndpoints.Csv(input).Should().Be(expected);
    }
}
