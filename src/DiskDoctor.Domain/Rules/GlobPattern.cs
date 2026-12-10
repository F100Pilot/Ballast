using DiskDoctor.Domain.Common;

namespace DiskDoctor.Domain.Rules;

/// <summary>
/// Case-insensitive Windows path glob: '*' and '?' within a segment, '**' for zero or more segments.
/// Patterns are already environment-expanded.
/// </summary>
public sealed class GlobPattern
{
    private readonly string[] _segments;
    private readonly string _literalPrefix;

    public GlobPattern(string pattern)
    {
        ArgumentException.ThrowIfNullOrEmpty(pattern);
        Pattern = pattern.Replace('/', '\\').TrimEnd('\\');
        _segments = Pattern.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        HasRecursiveWildcard = _segments.Contains("**");
        LiteralPrefixLength = _segments.TakeWhile(s => !HasWildcard(s)).Sum(s => s.Length + 1);
        _literalPrefix = string.Join('\\', _segments.TakeWhile(s => !HasWildcard(s)));
        IsLiteral = !_segments.Any(HasWildcard);
        var lastWildcard = _segments.Length > 0 && HasWildcard(_segments[^1]) && !_segments.Take(_segments.Length - 1).Any(HasWildcard);
        ContainerPath = lastWildcard && _segments.Length > 1 ? JoinSegments(_segments[..^1]) : null;
    }

    public string Pattern { get; }

    public bool HasRecursiveWildcard { get; }

    public bool IsLiteral { get; }

    /// <summary>Used to rank overlapping matches: longer literal prefix = more specific.</summary>
    public int LiteralPrefixLength { get; }

    /// <summary>For "X\*" or "X\*.ext" patterns: the literal directory X; otherwise null.</summary>
    public string? ContainerPath { get; }

    public bool IsMatch(string normalizedPath)
    {
        ArgumentNullException.ThrowIfNull(normalizedPath);

        // Fast path (called for every folder × every rule): reject on the literal prefix without allocating.
        if (_literalPrefix.Length > 0 && !normalizedPath.StartsWith(_literalPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (IsLiteral)
        {
            return normalizedPath.TrimEnd('\\').Length == _literalPrefix.Length;
        }

        var pathSegments = normalizedPath.TrimEnd('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (!HasRecursiveWildcard)
        {
            if (pathSegments.Length != _segments.Length)
            {
                return false;
            }

            for (var i = 0; i < _segments.Length; i++)
            {
                if (!SegmentMatches(_segments[i], pathSegments[i]))
                {
                    return false;
                }
            }

            return true;
        }

        return Match(0, pathSegments, 0, new Dictionary<(int, int), bool>());
    }

    private bool Match(int pi, string[] path, int si, Dictionary<(int, int), bool> memo)
    {
        if (memo.TryGetValue((pi, si), out var cached))
        {
            return cached;
        }

        bool result;
        if (pi == _segments.Length)
        {
            result = si == path.Length;
        }
        else if (_segments[pi] == "**")
        {
            result = Match(pi + 1, path, si, memo) || (si < path.Length && Match(pi, path, si + 1, memo));
        }
        else
        {
            result = si < path.Length && SegmentMatches(_segments[pi], path[si]) && Match(pi + 1, path, si + 1, memo);
        }

        memo[(pi, si)] = result;
        return result;
    }

    internal static bool SegmentMatches(string pattern, string text)
    {
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(text[t])))
            {
                p++;
                t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }

    private static bool HasWildcard(string segment) => segment.Contains('*', StringComparison.Ordinal) || segment.Contains('?', StringComparison.Ordinal);

    private static string JoinSegments(string[] segments)
    {
        var joined = string.Join('\\', segments);
        return WinPath.Normalize(segments.Length == 1 ? joined + "\\" : joined) ?? joined;
    }
}
