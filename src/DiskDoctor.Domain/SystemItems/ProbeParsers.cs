using System.Globalization;
using System.Text.RegularExpressions;

namespace DiskDoctor.Domain.SystemItems;

/// <summary>Restore points storage for one volume. Maximum is null when unbounded.</summary>
public sealed record ShadowStorage(string Volume, long UsedBytes, long AllocatedBytes, long? MaximumBytes);

/// <summary>DISM component store (WinSxS) analysis.</summary>
public sealed record ComponentStore(long ReportedBytes, long ActualBytes, long SharedWithWindowsBytes, long BackupsAndDisabledBytes, long CacheAndTemporaryBytes, int? ReclaimablePackages, bool? CleanupRecommended)
{
    /// <summary>What a component cleanup can typically free: superseded backups plus cache.</summary>
    public long ReclaimableBytes => BackupsAndDisabledBytes + CacheAndTemporaryBytes;
}

/// <summary>
/// Tolerant parsers for vssadmin and DISM output. The text is localised (English or Portuguese, depending on Windows),
/// so labels are not matched: values are taken by position inside each block. Anything unexpected returns null/empty,
/// and the UI then shows the raw text (ADR-0007).
/// </summary>
public static partial class ProbeParsers
{
    private const long KB = 1024;

    /// <summary>Parses <c>vssadmin list shadowstorage</c>. Each association block ends with three "label: size (n%)" lines: used, allocated, maximum.</summary>
    public static IReadOnlyList<ShadowStorage> ParseShadowStorage(string? text)
    {
        var result = new List<ShadowStorage>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        foreach (var block in Blocks(text))
        {
            var volume = Volume().Match(block.FirstOrDefault(l => Volume().IsMatch(l)) ?? string.Empty);
            var values = block.Where(l => l.Contains(':', StringComparison.Ordinal) && !Volume().IsMatch(l)).Select(ValueOf).ToList();
            if (!volume.Success || values.Count < 3)
            {
                continue;
            }

            var tail = values.Skip(values.Count - 3).ToList();
            if (ParseSize(tail[0]) is { } used && ParseSize(tail[1]) is { } allocated)
            {
                result.Add(new ShadowStorage(volume.Groups[1].Value.ToUpperInvariant(), used, allocated, ParseSize(tail[2])));
            }
        }

        return result;
    }

    /// <summary>
    /// Parses <c>DISM /Online /Cleanup-Image /AnalyzeComponentStore</c>: five sizes in a fixed order (reported, actual,
    /// shared, backups, cache), then the last-cleanup date, the reclaimable package count and the yes/no recommendation.
    /// </summary>
    public static ComponentStore? ParseComponentStore(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var values = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => LabelValue().IsMatch(l)).Select(ValueOf).ToList();
        var sizes = values.Select(ParseSize).ToList();
        var first = sizes.FindIndex(s => s is not null);
        if (first < 0 || first + 5 > sizes.Count || sizes.Skip(first).Take(5).Any(s => s is null))
        {
            return null;
        }

        var rest = values.Skip(first + 5).ToList();
        int? packages = rest.Select(v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : (int?)null).FirstOrDefault(n => n is not null);
        bool? recommended = rest.Count == 0 ? null : YesNo(rest[^1]);
        return new ComponentStore(sizes[first]!.Value, sizes[first + 1]!.Value, sizes[first + 2]!.Value, sizes[first + 3]!.Value, sizes[first + 4]!.Value, packages, recommended);
    }

    /// <summary>"4.12 GB", "4,12 GB", "192.94 MB", "1 024 KB" (binary units, as both tools use).</summary>
    public static long? ParseSize(string? value)
    {
        var m = Size().Match(value ?? string.Empty);
        if (!m.Success)
        {
            return null;
        }

        var number = m.Groups[1].Value.Replace(" ", string.Empty, StringComparison.Ordinal).Replace('\u00A0'.ToString(), string.Empty, StringComparison.Ordinal);
        number = number.Replace(',', '.');
        if (number.Count(c => c == '.') > 1 || !double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
        {
            return null;
        }

        var unit = m.Groups[2].Value.ToUpperInvariant();
        var factor = unit switch
        {
            "B" or "BYTES" => 1,
            "KB" => KB,
            "MB" => KB * KB,
            "GB" => KB * KB * KB,
            "TB" => KB * KB * KB * KB,
            _ => 0,
        };
        return factor == 0 ? null : (long)Math.Round(n * factor);
    }

    private static bool? YesNo(string value) => value.Trim().ToUpperInvariant() switch
    {
        "YES" or "SIM" => true,
        "NO" or "NÃO" or "NAO" => false,
        _ => null,
    };

    private static string ValueOf(string line) => line[(line.LastIndexOf(" :", StringComparison.Ordinal) is var i and >= 0 ? i + 2 : line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();

    /// <summary>Blocks separated by blank lines.</summary>
    private static IEnumerable<List<string>> Blocks(string text)
    {
        var current = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line))
            {
                if (current.Count > 0)
                {
                    yield return current;
                    current = [];
                }

                continue;
            }

            current.Add(line);
        }

        if (current.Count > 0)
        {
            yield return current;
        }
    }

    [GeneratedRegex(@"\(([A-Za-z]:)\)", RegexOptions.CultureInvariant)]
    private static partial Regex Volume();

    [GeneratedRegex(@"^\s*\S.*\s:\s*\S", RegexOptions.CultureInvariant)]
    private static partial Regex LabelValue();

    [GeneratedRegex(@"^\s*([0-9][0-9 \u00A0]*(?:[.,][0-9]+)?)\s*(bytes|B|KB|MB|GB|TB)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Size();
}
