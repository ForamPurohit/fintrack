using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FinTrack.Infrastructure.Import;

public sealed record StatementLine(int LineNumber, DateOnly Date, decimal Amount, string? Reference, string Currency, string Fingerprint);

public sealed record StatementError(int LineNumber, string Message);

public sealed record ParsedStatement(
    IReadOnlyList<StatementLine> Credits, int DebitsSkipped, IReadOnlyList<StatementError> Errors);

/// <summary>
/// Parses a bank statement CSV export. A header row is required with the columns
/// <c>date</c>, <c>amount</c> and <c>reference</c> (any order, any case) and optionally <c>currency</c>.
/// Only credits (money in) become payments; debits are counted and skipped.
/// Each line gets a stable fingerprint so importing the same file twice does nothing the second time.
/// </summary>
public static class BankStatementParser
{
    public const int MaxRows = 5000;
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy/MM/dd", "yyyyMMdd"];

    public static ParsedStatement Parse(TextReader reader, string defaultCurrency = "CAD")
    {
        var credits = new List<StatementLine>();
        var errors = new List<StatementError>();
        var debits = 0;

        var header = reader.ReadLine();
        if (header is null)
            return new ParsedStatement(credits, 0, [new StatementError(1, "The file is empty.")]);

        var columns = SplitCsv(header).Select(c => c.Trim().ToLowerInvariant()).ToList();
        int Col(string name) => columns.IndexOf(name);
        var (iDate, iAmount, iRef, iCur) = (Col("date"), Col("amount"), Col("reference"), Col("currency"));
        if (iDate < 0 || iAmount < 0 || iRef < 0)
            return new ParsedStatement(credits, 0,
                [new StatementError(1, "The header row must include date, amount and reference columns.")]);

        // Identical lines in one file (two $100 e-Transfers on the same day) are both real payments,
        // so the occurrence count is part of the fingerprint.
        var seen = new Dictionary<string, int>();
        var lineNumber = 1;
        string? raw;
        while ((raw = reader.ReadLine()) is not null)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (credits.Count + debits + errors.Count >= MaxRows)
            {
                errors.Add(new StatementError(lineNumber, $"Only the first {MaxRows} rows are imported. Split the file and import the rest."));
                break;
            }

            var cells = SplitCsv(raw);
            string Cell(int i) => i >= 0 && i < cells.Count ? cells[i].Trim() : "";

            if (!DateOnly.TryParseExact(Cell(iDate), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                errors.Add(new StatementError(lineNumber, $"'{Cell(iDate)}' is not a date in YYYY-MM-DD format."));
                continue;
            }

            var amountText = Cell(iAmount).Replace("$", "").Replace(",", "").Replace(" ", "");
            var negative = amountText.StartsWith('(') && amountText.EndsWith(')');   // accounting style (12.50)
            if (!decimal.TryParse(amountText.Trim('(', ')'), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            {
                errors.Add(new StatementError(lineNumber, $"'{Cell(iAmount)}' is not an amount."));
                continue;
            }
            if (negative) amount = -amount;
            if (amount <= 0) { debits++; continue; }

            var currency = iCur >= 0 && Cell(iCur).Length == 3 ? Cell(iCur).ToUpperInvariant() : defaultCurrency;
            if (currency is not ("CAD" or "USD"))
            {
                errors.Add(new StatementError(lineNumber, $"Currency {currency} is not supported. Use CAD or USD."));
                continue;
            }

            amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            var reference = Cell(iRef) is { Length: > 0 } r ? r[..Math.Min(r.Length, 200)] : null;
            var key = $"{date:yyyy-MM-dd}|{amount.ToString(CultureInfo.InvariantCulture)}|{currency}|{reference}";
            seen[key] = seen.GetValueOrDefault(key) + 1;

            credits.Add(new StatementLine(lineNumber, date, amount, reference, currency, Hash($"{key}|{seen[key]}")));
        }

        return new ParsedStatement(credits, debits, errors);
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    /// <summary>RFC 4180-style split: handles quoted fields, commas inside quotes and doubled quotes.</summary>
    internal static List<string> SplitCsv(string line)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else sb.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { cells.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        cells.Add(sb.ToString());
        return cells;
    }
}
