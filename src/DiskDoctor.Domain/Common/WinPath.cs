namespace DiskDoctor.Domain.Common;

/// <summary>
/// Windows path helpers implemented without System.IO.Path so that the domain behaves
/// identically on every OS (tests run on Linux and Windows).
/// </summary>
public static class WinPath
{
    public const char Separator = '\\';

    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    public static string Combine(string directory, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentException.ThrowIfNullOrEmpty(name);
        return directory[^1] == Separator ? directory + name : directory + Separator + name;
    }

    /// <summary>Returns the file or directory name (last segment).</summary>
    public static string GetName(string path)
    {
        var trimmed = path.TrimEnd(Separator);
        var index = trimmed.LastIndexOf(Separator);
        return index < 0 ? trimmed : trimmed[(index + 1)..];
    }

    /// <summary>Returns the parent of a normalized path, or null for a root.</summary>
    public static string? GetParent(string normalizedPath)
    {
        if (IsRoot(normalizedPath))
        {
            return null;
        }

        var index = normalizedPath.LastIndexOf(Separator);
        if (index < 0)
        {
            return null;
        }

        // "C:\Users" -> "C:\" (keep the root separator).
        return index == 2 && normalizedPath[1] == ':' ? normalizedPath[..3] : normalizedPath[..index];
    }

    public static bool IsRoot(string normalizedPath) =>
        normalizedPath.Length == 3 && normalizedPath[1] == ':' && normalizedPath[2] == Separator;

    public static bool AreSame(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="path"/> equals <paramref name="ancestor"/> or is inside it. Both must be normalized.</summary>
    public static bool IsSameOrUnder(string path, string ancestor)
    {
        if (AreSame(path, ancestor))
        {
            return true;
        }

        if (!path.StartsWith(ancestor, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return ancestor[^1] == Separator || path[ancestor.Length] == Separator;
    }

    /// <summary>
    /// Lexical normalization: '/' to '\', strips \\?\ prefixes, collapses '.', '..' and duplicate separators,
    /// removes trailing separators (except on roots) and upper-cases the drive letter.
    /// Returns null for relative or malformed paths.
    /// </summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var p = path.Trim().Replace('/', Separator);
        if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            p = @"\\" + p[8..];
        }
        else if (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            p = p[4..];
        }

        string prefix;
        string rest;
        if (p.Length >= 2 && char.IsAsciiLetter(p[0]) && p[1] == ':')
        {
            if (p.Length > 2 && p[2] != Separator)
            {
                return null; // drive-relative ("C:foo") is ambiguous
            }

            prefix = char.ToUpperInvariant(p[0]) + @":\";
            rest = p.Length > 3 ? p[3..] : string.Empty;
        }
        else if (p.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = p[2..].Split(Separator, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                return null;
            }

            prefix = @"\\" + parts[0] + Separator + parts[1] + Separator;
            rest = string.Join(Separator, parts.Skip(2));
        }
        else
        {
            return null;
        }

        var stack = new List<string>();
        foreach (var segment in rest.Split(Separator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (stack.Count == 0)
                {
                    return null; // escapes the root
                }

                stack.RemoveAt(stack.Count - 1);
                continue;
            }

            // Windows ignores trailing dots and spaces in names: "Windows." == "Windows".
            var cleaned = segment.TrimEnd('.', ' ');
            if (cleaned.Length == 0)
            {
                return null;
            }

            stack.Add(cleaned);
        }

        var joined = prefix + string.Join(Separator, stack);
        return stack.Count == 0 && prefix.StartsWith(@"\\", StringComparison.Ordinal) ? joined.TrimEnd(Separator) : joined;
    }

    public static int Depth(string normalizedPath) =>
        IsRoot(normalizedPath) ? 0 : normalizedPath.TrimEnd(Separator).Count(c => c == Separator);
}
