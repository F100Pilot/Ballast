using System.Globalization;
using System.Text;

namespace DiskDoctor.Domain.Reporting;

/// <summary>One CSV cell: free text (escaped and injection-guarded) or a number (written raw).</summary>
public readonly record struct CsvField
{
    private CsvField(string value, bool isNumber)
    {
        Value = value;
        IsNumber = isNumber;
    }

    public string Value { get; }

    public bool IsNumber { get; }

    public static CsvField Text(string? text) => new(text ?? string.Empty, isNumber: false);

    public static CsvField Number(long number) => new(number.ToString(CultureInfo.InvariantCulture), isNumber: true);
}

/// <summary>
/// Minimal RFC 4180 writer using ';' as separator (Excel pt-PT default) and CRLF line endings.
/// Text cells starting with a formula trigger are prefixed with a single quote (CSV injection guard).
/// </summary>
public static class CsvWriter
{
    public const char Separator = ';';

    private static readonly char[] FormulaTriggers = ['=', '+', '-', '@', '\t', '\r'];

    private static readonly System.Buffers.SearchValues<char> QuoteTriggers = System.Buffers.SearchValues.Create([Separator, '"', '\r', '\n']);

    /// <summary>Builds the CSV text (no BOM; see <see cref="ToBytes"/>).</summary>
    public static string Write(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<CsvField>> rows)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(rows);
        var sb = new StringBuilder();
        AppendRow(sb, header.Select(CsvField.Text));
        foreach (var row in rows)
        {
            AppendRow(sb, row);
        }

        return sb.ToString();
    }

    /// <summary>UTF-8 bytes preceded by a BOM so Excel detects the encoding.</summary>
    public static byte[] ToBytes(string csv)
    {
        ArgumentNullException.ThrowIfNull(csv);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(csv)];
    }

    private static void AppendRow(StringBuilder sb, IEnumerable<CsvField> fields)
    {
        var first = true;
        foreach (var field in fields)
        {
            if (!first)
            {
                sb.Append(Separator);
            }

            first = false;
            sb.Append(Escape(field));
        }

        sb.Append("\r\n");
    }

    private static string Escape(CsvField field)
    {
        if (field.IsNumber)
        {
            return field.Value;
        }

        var text = field.Value;
        if (text.Length > 0 && Array.IndexOf(FormulaTriggers, text[0]) >= 0)
        {
            text = "'" + text;
        }

        return text.AsSpan().IndexOfAny(QuoteTriggers) >= 0
            ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : text;
    }
}
