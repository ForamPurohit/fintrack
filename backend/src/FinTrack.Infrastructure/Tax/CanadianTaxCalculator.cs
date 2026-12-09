using FinTrack.Infrastructure.Domain;

namespace FinTrack.Infrastructure.Tax;

public sealed record TaxBreakdown(decimal Subtotal, decimal Gst, decimal Pst, decimal Hst)
{
    public decimal Total => Subtotal + Gst + Pst + Hst;
}

public interface ITaxCalculator
{
    TaxBreakdown Calculate(decimal subtotal, Province province);
}

/// <summary>
/// Canadian sales tax by province. Rates change over time (e.g. Nova Scotia HST went from 15% to 14%
/// on 2025-04-01), so production code should load them from a dated, configurable rate table and
/// verify against CRA and provincial sources. QST (Quebec) and RST (Manitoba) are reported as "Pst".
/// </summary>
public sealed class CanadianTaxCalculator : ITaxCalculator
{
    private const decimal GstRate = 0.05m;

    private static readonly IReadOnlyDictionary<Province, decimal> HstRates = new Dictionary<Province, decimal>
    {
        [Province.ON] = 0.13m,
        [Province.NB] = 0.15m,
        [Province.NL] = 0.15m,
        [Province.PE] = 0.15m,
        [Province.NS] = 0.14m,
    };

    private static readonly IReadOnlyDictionary<Province, decimal> PstRates = new Dictionary<Province, decimal>
    {
        [Province.BC] = 0.07m,
        [Province.MB] = 0.07m,
        [Province.SK] = 0.06m,
        [Province.QC] = 0.09975m,
    };

    public TaxBreakdown Calculate(decimal subtotal, Province province)
    {
        if (subtotal < 0) throw new ArgumentOutOfRangeException(nameof(subtotal), "Subtotal cannot be negative.");
        subtotal = Round(subtotal);

        if (HstRates.TryGetValue(province, out var hst))
            return new TaxBreakdown(subtotal, 0m, 0m, Round(subtotal * hst));

        var gst = Round(subtotal * GstRate);
        var pst = PstRates.TryGetValue(province, out var p) ? Round(subtotal * p) : 0m;
        return new TaxBreakdown(subtotal, gst, pst, 0m);
    }

    private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
