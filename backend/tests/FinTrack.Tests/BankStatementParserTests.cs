using FinTrack.Infrastructure.Import;
using FluentAssertions;
using Xunit;

namespace FinTrack.Tests;

public class BankStatementParserTests
{
    private static ParsedStatement Parse(string csv) => BankStatementParser.Parse(new StringReader(csv));

    [Fact]
    public void Imports_credits_and_skips_debits()
    {
        var result = Parse("""
            Date,Description,Amount,Reference
            2026-10-01,Deposit,"1,130.00",EFT INV-1001
            2026-10-02,Rent,-2500.00,PAD RENT
            2026-10-03,Fee,(12.50),SERVICE FEE
            """);

        result.Credits.Should().ContainSingle();
        result.Credits[0].Amount.Should().Be(1130.00m);
        result.Credits[0].Reference.Should().Be("EFT INV-1001");
        result.DebitsSkipped.Should().Be(2);
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Same_file_gives_same_fingerprints_so_reimport_is_a_no_op()
    {
        const string csv = "date,amount,reference\n2026-10-01,100.00,ETRANSFER\n";
        Parse(csv).Credits[0].Fingerprint.Should().Be(Parse(csv).Credits[0].Fingerprint);
    }

    [Fact]
    public void Identical_lines_in_one_file_are_kept_as_separate_payments()
    {
        var result = Parse("date,amount,reference\n2026-10-01,100.00,ETRANSFER\n2026-10-01,100.00,ETRANSFER\n");

        result.Credits.Should().HaveCount(2);
        result.Credits.Select(c => c.Fingerprint).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Reports_bad_rows_with_line_numbers_and_keeps_good_ones()
    {
        var result = Parse("date,amount,reference\n01/10/2026,100,A\n2026-10-02,abc,B\n2026-10-03,50,C\n");

        result.Credits.Should().ContainSingle(c => c.Reference == "C");
        result.Errors.Select(e => e.LineNumber).Should().Equal(2, 3);
    }

    [Fact]
    public void Rejects_missing_required_columns()
    {
        Parse("when,how much\n2026-10-01,10\n").Errors.Should().ContainSingle().Which.LineNumber.Should().Be(1);
    }

    [Fact]
    public void Splits_quoted_fields_with_commas_and_quotes()
    {
        BankStatementParser.SplitCsv("a,\"b, c\",\"say \"\"hi\"\"\"").Should().Equal("a", "b, c", "say \"hi\"");
    }

    [Fact]
    public void Empty_file_is_an_error()
    {
        Parse("").Errors.Should().ContainSingle().Which.Message.Should().Contain("empty");
    }

    [Theory]
    [InlineData("2026-10-01")]
    [InlineData("2026/10/01")]
    [InlineData("20261001")]
    public void Accepts_common_iso_date_formats(string date)
    {
        Parse($"date,amount,reference\n{date},10,A\n").Credits.Should().ContainSingle()
            .Which.Date.Should().Be(new DateOnly(2026, 10, 1));
    }

    [Fact]
    public void Columns_can_be_in_any_order_and_case()
    {
        var line = Parse("REFERENCE,Currency,AMOUNT,Date\nWIRE 1,usd,$1,250.50,2026-10-01\n");
        // "$1,250.50" unquoted splits into two cells; quoted amounts are required for thousands separators
        line.Errors.Should().ContainSingle();

        var quoted = Parse("REFERENCE,Currency,AMOUNT,Date\nWIRE 1,usd,\"$1,250.50\",2026-10-01\n").Credits.Single();
        quoted.Amount.Should().Be(1250.50m);
        quoted.Currency.Should().Be("USD");
        quoted.Reference.Should().Be("WIRE 1");
    }

    [Fact]
    public void Unsupported_currency_is_reported()
    {
        Parse("date,amount,reference,currency\n2026-10-01,10,A,EUR\n").Errors.Should().ContainSingle()
            .Which.Message.Should().Contain("EUR");
    }

    [Fact]
    public void Blank_reference_becomes_null_and_blank_lines_are_ignored()
    {
        var result = Parse("date,amount,reference\n\n2026-10-01,10,\n\n");
        result.Credits.Should().ContainSingle().Which.Reference.Should().BeNull();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Stops_after_the_row_limit()
    {
        var rows = string.Concat(Enumerable.Range(0, BankStatementParser.MaxRows + 10).Select(i => $"2026-10-01,{i + 1},R{i}\n"));
        var result = Parse("date,amount,reference\n" + rows);

        result.Credits.Should().HaveCount(BankStatementParser.MaxRows);
        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("Only the first");
    }

    [Fact]
    public void Different_amounts_produce_different_fingerprints()
    {
        var a = Parse("date,amount,reference\n2026-10-01,10.00,A\n").Credits[0].Fingerprint;
        var b = Parse("date,amount,reference\n2026-10-01,10.01,A\n").Credits[0].Fingerprint;
        a.Should().NotBe(b);
    }

    [Fact]
    public void Empty_file_is_an_error()
    {
        Parse("").Errors.Should().ContainSingle().Which.Message.Should().Contain("empty");
    }

    [Fact]
    public void Columns_can_be_in_any_order_and_case()
    {
        var result = Parse("REFERENCE,Amount,DATE\nABC,10.00,2026-10-01\n");
        result.Credits.Should().ContainSingle().Which.Reference.Should().Be("ABC");
    }

    [Theory]
    [InlineData("2026-10-01")]
    [InlineData("2026/10/01")]
    [InlineData("20261001")]
    public void Accepts_iso_date_variants(string date)
    {
        Parse($"date,amount,reference\n{date},10,X\n").Credits.Single().Date.Should().Be(new DateOnly(2026, 10, 1));
    }

    [Fact]
    public void Reads_currency_column_and_rejects_unsupported_currencies()
    {
        var result = Parse("date,amount,reference,currency\n2026-10-01,10,A,usd\n2026-10-01,10,B,EUR\n");

        result.Credits.Single().Currency.Should().Be("USD");
        result.Errors.Single().Message.Should().Contain("EUR");
    }

    [Fact]
    public void Defaults_currency_when_column_missing()
    {
        Parse("date,amount,reference\n2026-10-01,10,A\n").Credits.Single().Currency.Should().Be("CAD");
    }

    [Fact]
    public void Blank_reference_becomes_null_and_long_ones_are_truncated()
    {
        var longRef = new string('x', 300);
        var result = Parse($"date,amount,reference\n2026-10-01,10,\n2026-10-02,11,{longRef}\n");

        result.Credits[0].Reference.Should().BeNull();
        result.Credits[1].Reference.Should().HaveLength(200);
    }

    [Fact]
    public void Skips_blank_lines()
    {
        Parse("date,amount,reference\n\n2026-10-01,10,A\n\n").Credits.Should().ContainSingle();
    }

    [Fact]
    public void Zero_amount_is_not_a_credit()
    {
        var result = Parse("date,amount,reference\n2026-10-01,0.00,A\n");
        result.Credits.Should().BeEmpty();
        result.DebitsSkipped.Should().Be(1);
    }

    [Fact]
    public void Stops_at_the_row_limit()
    {
        var rows = string.Concat(Enumerable.Range(0, BankStatementParser.MaxRows + 5).Select(i => $"2026-10-01,{i + 1},R{i}\n"));
        var result = Parse("date,amount,reference\n" + rows);

        result.Credits.Should().HaveCount(BankStatementParser.MaxRows);
        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("Split the file");
    }

    [Fact]
    public void Rounds_amounts_to_cents()
    {
        Parse("date,amount,reference\n2026-10-01,10.005,A\n").Credits.Single().Amount.Should().Be(10.01m);
    }
}
