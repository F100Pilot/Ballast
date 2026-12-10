using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;

namespace DiskDoctor.Domain.Cleanup;

/// <summary>Expands an environment-resolved glob into existing paths using the directory reader.</summary>
public static class PathExpander
{
    public static IReadOnlyList<(string Path, FsEntry Entry)> Expand(string pattern, IDirectoryReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var segments = pattern.Replace('/', '\\').TrimEnd('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Contains("**"))
        {
            return [];
        }

        var current = new List<(string Path, FsEntry? Entry)>();
        if (segments[0].Contains('?', StringComparison.Ordinal) || segments[0].Contains('*', StringComparison.Ordinal))
        {
            return []; // drive wildcards are only used by non-actionable rules
        }

        current.Add((segments[0] + "\\", null));
        for (var i = 1; i < segments.Length; i++)
        {
            var segment = segments[i];
            var next = new List<(string, FsEntry?)>();
            var wildcard = segment.Contains('*', StringComparison.Ordinal) || segment.Contains('?', StringComparison.Ordinal);
            foreach (var (path, _) in current)
            {
                if (!wildcard)
                {
                    var candidate = WinPath.Combine(path, segment);
                    var entry = reader.GetEntry(candidate);
                    if (entry is not null)
                    {
                        next.Add((candidate, entry));
                    }

                    continue;
                }

                IEnumerable<FsEntry> children;
                try
                {
                    children = reader.Enumerate(path).ToList();
                }
                catch (DirectoryReadException)
                {
                    continue;
                }

                foreach (var child in children)
                {
                    if (Rules.GlobPattern.SegmentMatches(segment, child.Name))
                    {
                        next.Add((WinPath.Combine(path, child.Name), child));
                    }
                }
            }

            current = next;
            if (current.Count == 0)
            {
                break;
            }
        }

        return current
            .Where(c => c.Entry is not null)
            .Select(c => (WinPath.Normalize(c.Path)!, c.Entry!))
            .ToList();
    }
}
