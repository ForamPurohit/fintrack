using FinTrack.Infrastructure.Domain;
using FinTrack.Infrastructure.Tax;
using FluentAssertions;
using Xunit;

namespace FinTrack.Tests;

public class CanadianTaxCalculatorTests
{
    private readonly CanadianTaxCalculator _sut = new();

    [Theory]
    [InlineData(Province.ON, 100, 0, 0, 13, 113)]
    [InlineData(Province.NS, 100, 0, 0, 14, 114)]
    [InlineData(Province.BC, 100, 5, 7, 0, 112)]
    [InlineData(Province.QC, 100, 5, 9.98, 0, 114.98)]
    [InlineData(Province.AB, 100, 5, 0, 0, 105)]
    [InlineData(Province.YT, 100, 5, 0, 0, 105)]
    [InlineData(Province.NT, 100, 5, 0, 0, 105)]
    [InlineData(Province.NU, 100, 5, 0, 0, 105)]
    [InlineData(Province.MB, 100, 5, 7, 0, 112)]
    [InlineData(Province.SK, 100, 5, 6, 0, 111)]
    [InlineData(Province.NB, 100, 0, 0, 15, 115)]
    [InlineData(Province.NL, 100, 0, 0, 15, 115)]
    [InlineData(Province.PE, 100, 0, 0, 15, 115)]
    [InlineData(Province.NT, 100, 5, 0, 0, 105)]
    [InlineData(Province.NU, 100, 5, 0, 0, 105)]
    [InlineData(Province.MB, 100, 5, 7, 0, 112)]
    [InlineData(Province.SK, 100, 5, 6, 0, 111)]
    [InlineData(Province.NB, 100, 0, 0, 15, 115)]
    [InlineData(Province.NL, 100, 0, 0, 15, 115)]
    [InlineData(Province.PE, 100, 0, 0, 15, 115)]
    public void Applies_provincial_rules(Province province, double subtotal, double gst, double pst, double hst, double total)
    {
        // xUnit attributes cannot hold decimals, so values arrive as double and are converted here.
        var result = _sut.Calculate((decimal)subtotal, province);

        result.Gst.Should().Be((decimal)gst);
        result.Pst.Should().Be((decimal)pst);
        result.Hst.Should().Be((decimal)hst);
        result.Total.Should().Be((decimal)total);
    }

    [Fact]
    public void Rounds_half_cents_away_from_zero()
    {
        // 0.50 * 13% = 0.065, which must round up to 0.07 (not banker's rounding to 0.06)
        _sut.Calculate(0.50m, Province.ON).Hst.Should().Be(0.07m);
    }

    [Fact]
    public void Every_province_and_territory_is_supported()
    {
        foreach (var province in Enum.GetValues<Province>())
            _sut.Calculate(100m, province).Total.Should().BeGreaterThan(100m, $"{province} should levy sales tax");
    }

    [Fact]
    public void Zero_subtotal_has_zero_tax()
    {
        _sut.Calculate(0m, Province.ON).Total.Should().Be(0m);
    }

    [Fact]
    public void Subtotal_is_rounded_to_cents_before_tax()
    {
        _sut.Calculate(10.005m, Province.AB).Subtotal.Should().Be(10.01m);
    }

    [Fact]
    public void Every_province_is_covered()
    {
        foreach (var province in Enum.GetValues<Province>())
            _sut.Calculate(100m, province).Total.Should().BeGreaterThan(100m, $"{province} must apply some tax");
    }

    [Fact]
    public void Rounds_subtotal_to_cents_before_taxing()
    {
        var result = _sut.Calculate(10.005m, Province.AB);
        result.Subtotal.Should().Be(10.01m);
        result.Gst.Should().Be(0.50m);
    }

    [Fact]
    public void Zero_subtotal_has_zero_tax()
    {
        _sut.Calculate(0m, Province.ON).Total.Should().Be(0m);
    }

    [Fact]
    public void Rejects_negative_subtotal()
    {
        var act = () => _sut.Calculate(-1m, Province.ON);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
