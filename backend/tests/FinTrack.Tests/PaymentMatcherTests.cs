using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Matching;
using FluentAssertions;
using Xunit;

namespace FinTrack.Tests;

public class PaymentMatcherTests
{
    private static Invoice Inv(string number, decimal total, string currency = "CAD") =>
        new() { Id = Guid.NewGuid(), InvoiceNumber = number, Total = total, Currency = currency };

    private static Payment Pay(decimal amount, string? reference = null, string currency = "CAD") =>
        new() { Id = Guid.NewGuid(), Amount = amount, Reference = reference, Currency = currency };

    [Fact]
    public void Matches_on_reference_and_amount()
    {
        var target = Inv("INV-1002", 113m);
        var result = PaymentMatcher.Match(Pay(113m, "EFT payment for INV-1002"), [Inv("INV-1001", 113m), target]);

        result.Outcome.Should().Be(MatchOutcome.Matched);
        result.Invoice.Should().BeSameAs(target);
    }

    [Fact]
    public void Flags_reference_match_with_wrong_amount()
    {
        var result = PaymentMatcher.Match(Pay(100m, "INV-1002"), [Inv("INV-1002", 113m)]);

        result.Outcome.Should().Be(MatchOutcome.NeedsReview);
        result.Reason.Should().Contain("differs");
    }

    [Fact]
    public void Matches_unique_amount_without_reference()
    {
        var result = PaymentMatcher.Match(Pay(250m), [Inv("A", 100m), Inv("B", 250m)]);
        result.Outcome.Should().Be(MatchOutcome.Matched);
    }

    [Fact]
    public void Sends_ambiguous_amounts_to_review()
    {
        var result = PaymentMatcher.Match(Pay(250m), [Inv("A", 250m), Inv("B", 250m)]);
        result.Outcome.Should().Be(MatchOutcome.NeedsReview);
        result.Invoice.Should().BeNull();
    }

    [Fact]
    public void Ignores_invoices_in_other_currencies()
    {
        var result = PaymentMatcher.Match(Pay(250m, currency: "CAD"), [Inv("A", 250m, "USD")]);
        result.Outcome.Should().Be(MatchOutcome.NeedsReview);
    }

    [Fact]
    public void Reference_matching_is_case_insensitive()
    {
        var result = PaymentMatcher.Match(Pay(50m, "payment inv-77"), [Inv("INV-77", 50m), Inv("INV-78", 50m)]);
        result.Outcome.Should().Be(MatchOutcome.Matched);
        result.Invoice!.InvoiceNumber.Should().Be("INV-77");
    }

    [Fact]
    public void Reference_naming_two_invoices_falls_back_to_amount()
    {
        var result = PaymentMatcher.Match(Pay(10m, "INV-1 and INV-2"), [Inv("INV-1", 10m), Inv("INV-2", 20m)]);
        result.Outcome.Should().Be(MatchOutcome.Matched);
        result.Invoice!.InvoiceNumber.Should().Be("INV-1");
    }

    [Fact]
    public void No_open_invoices_means_review()
    {
        var result = PaymentMatcher.Match(Pay(10m, "INV-1"), []);
        result.Outcome.Should().Be(MatchOutcome.NeedsReview);
        result.Reason.Should().Be("No open invoice with this amount.");
    }

    [Fact]
    public void Reference_match_is_case_insensitive()
    {
        var result = PaymentMatcher.Match(Pay(113m, "payment inv-1002"), [Inv("INV-1002", 113m)]);
        result.Outcome.Should().Be(MatchOutcome.Matched);
    }

    [Fact]
    public void Ambiguous_reference_falls_back_to_amount()
    {
        // "INV-10" contains both "INV-1" and "INV-10", so the reference alone can't decide.
        var target = Inv("INV-10", 50m);
        var result = PaymentMatcher.Match(Pay(50m, "INV-10"), [Inv("INV-1", 20m), target]);

        result.Outcome.Should().Be(MatchOutcome.Matched);
        result.Invoice.Should().BeSameAs(target);
    }

    [Fact]
    public void Nothing_open_goes_to_review()
    {
        var result = PaymentMatcher.Match(Pay(10m, "INV-1"), []);
        result.Outcome.Should().Be(MatchOutcome.NeedsReview);
        result.Reason.Should().Be("No open invoice with this amount.");
    }

    [Fact]
    public void Whitespace_reference_is_treated_as_missing()
    {
        var result = PaymentMatcher.Match(Pay(10m, "   "), [Inv("A", 10m)]);
        result.Outcome.Should().Be(MatchOutcome.Matched);
    }
}
