using System.Globalization;

namespace DiskDoctor.Domain.Common;

/// <summary>PT-PT formatting of sizes and counts (decimal comma, binary units labelled like Explorer).</summary>
public static class ByteFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    private static readonly NumberFormatInfo PtNumbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = "\u00A0",
        NegativeSign = "\u2212",
    };

    public static string Format(long bytes)
    {
        var negative = bytes < 0;
        double value = Math.Abs((double)bytes);
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var number = unit == 0 || value >= 100
            ? value.ToString("0", PtNumbers)
            : value.ToString("0.0", PtNumbers);
        return (negative ? "\u2212" : string.Empty) + number + "\u00A0" + Units[unit];
    }

    public static string FormatSigned(long bytes) => bytes > 0 ? "+" + Format(bytes) : Format(bytes);

    public static string FormatCount(long count) => count.ToString("#,0", PtNumbers);

    /// <summary>PT-PT percentage: one decimal below 10 %, none above; tiny non-zero shares show as "&lt; 0,1 %".</summary>
    public static string FormatPercent(double fraction)
    {
        if (double.IsNaN(fraction) || fraction <= 0)
        {
            return "0\u00A0%";
        }

        if (fraction < 0.001)
        {
            return "<\u00A00,1\u00A0%";
        }

        return (fraction * 100).ToString(fraction < 0.1 ? "0.0" : "0", PtNumbers) + "\u00A0%";
    }

    /// <summary>Share of a part in a whole as a percentage; "—" when the whole is unknown.</summary>
    public static string FormatShare(long part, long whole) => whole <= 0 ? "—" : FormatPercent((double)part / whole);
}
