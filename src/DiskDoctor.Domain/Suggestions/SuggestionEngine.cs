using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.Domain.Suggestions;

public enum SuggestionKind
{
    /// <summary>Can be cleaned by DiskDoctor after a dry-run.</summary>
    Cleanup,

    /// <summary>Only advice; DiskDoctor never acts on it.</summary>
    Advice,
}

public enum SuggestionWarning
{
    SharedByHardlinks,
    RecentlyModified,
    MayRequireAdmin,
    LargeItem,
    Estimate,
}

public sealed record Suggestion(
    Rule Rule,
    SuggestionKind Kind,
    long EstimatedApparentBytes,
    long EstimatedReclaimableBytes,
    IReadOnlyList<string> Locations,
    IReadOnlyList<SuggestionWarning> Warnings,
    DateTime LastWriteUtc)
{
    public string? Advice => Rule.Advice;
}

/// <summary>
/// Turns a scan into ranked, explained suggestions (US-10.2). Figures are estimates from the scan;
/// the dry-run computes the exact list before anything can be cleaned.
/// </summary>
public sealed class SuggestionEngine
{
    public const long MinimumBytes = 1024 * 1024;
    public const long AdviceMinimumBytes = 1024L * 1024 * 1024;

    private readonly RuleSet _rules;
    private readonly RuleMatcher _matcher;
    private readonly TimeProvider _time;

    public SuggestionEngine(RuleSet rules, RuleMatcher matcher, TimeProvider time)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _matcher = matcher ?? throw new ArgumentNullException(nameof(matcher));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public IReadOnlyList<Suggestion> Build(ScanResult scan)
    {
        ArgumentNullException.ThrowIfNull(scan);
        var now = _time.GetUtcNow().UtcDateTime;
        var suggestions = new List<Suggestion>();
        foreach (var rule in _rules.Rules.Where(r => r.Enabled))
        {
            var (apparent, reclaimable, locations, newest) = Estimate(rule, scan, now);
            var kind = rule.IsActionable ? SuggestionKind.Cleanup : SuggestionKind.Advice;
            var threshold = kind == SuggestionKind.Cleanup ? MinimumBytes : AdviceMinimumBytes;
            if (apparent < threshold || (kind == SuggestionKind.Advice && rule.Advice is null))
            {
                continue;
            }

            var warnings = new List<SuggestionWarning> { SuggestionWarning.Estimate };
            if (reclaimable < apparent * 0.9)
            {
                warnings.Add(SuggestionWarning.SharedByHardlinks);
            }

            if (newest > now - Cleanup.CleanupPlanner.RecentThreshold && rule.Classification == Classification.Review)
            {
                warnings.Add(SuggestionWarning.RecentlyModified);
            }

            if (rule.MayRequireAdmin)
            {
                warnings.Add(SuggestionWarning.MayRequireAdmin);
            }

            if (apparent >= Cleanup.CleanupPlanner.LargeItemThreshold && rule.Classification == Classification.Review)
            {
                warnings.Add(SuggestionWarning.LargeItem);
            }

            suggestions.Add(new Suggestion(rule, kind, apparent, reclaimable, locations, warnings, newest));
        }

        return suggestions
            .OrderBy(s => s.Kind)
            .ThenBy(s => s.Rule.Classification)
            .ThenByDescending(s => s.Kind == SuggestionKind.Cleanup ? s.EstimatedReclaimableBytes : s.EstimatedApparentBytes)
            .ToList();
    }

    private (long Apparent, long Reclaimable, List<string> Locations, DateTime Newest) Estimate(Rule rule, ScanResult scan, DateTime now)
    {
        var cutoff = rule.MinAgeHours > 0 ? now - TimeSpan.FromHours(rule.MinAgeHours) : DateTime.MaxValue;
        long apparent = 0, reclaimable = 0;
        var newest = DateTime.MinValue;
        var locations = new List<string>();
        foreach (var pattern in _matcher.PatternsOf(rule))
        {
            if (rule.Target == TargetKind.Directory && pattern.IsLiteral)
            {
                var path = WinPath.Normalize(pattern.Pattern);
                if (path is not null && scan.Find(path) is { } node && !locations.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    apparent += node.ApparentBytes;
                    reclaimable += node.ReclaimableBytes;
                    newest = Max(newest, node.LastWriteUtc);
                    locations.Add(path);
                }

                continue;
            }

            if (pattern.ContainerPath is { } container && scan.Find(container) is { } parent && rule.Target != TargetKind.Files)
            {
                // "X\*": each child is an item. Honors excludes and the rule's minimum age; files beyond the
                // per-directory top N are only known in aggregate (the dry-run computes the exact list).
                foreach (var child in parent.Children.Where(c => c.LastWriteUtc <= cutoff && !_matcher.IsExcluded(rule, c.FullPath)))
                {
                    apparent += child.ApparentBytes;
                    reclaimable += child.ReclaimableBytes;
                    newest = Max(newest, child.LastWriteUtc);
                    locations.Add(child.FullPath);
                }

                foreach (var file in parent.TopFiles.Where(f => f.LastWriteUtc <= cutoff && !_matcher.IsExcluded(rule, f.FullPath)))
                {
                    apparent += file.Size;
                    reclaimable += file.LinkCount == 1 ? file.Size : 0;
                    newest = Max(newest, file.LastWriteUtc);
                    locations.Add(file.FullPath);
                }

                if (rule.MinAgeHours == 0)
                {
                    apparent += parent.OtherFilesBytes;
                }

                continue;
            }

            // File patterns: use the files the scan kept (large files + top files of the container).
            var files = scan.LargeFiles.AsEnumerable();
            if (pattern.ContainerPath is { } dir && scan.Find(dir) is { } dirNode)
            {
                files = files.Concat(dirNode.TopFiles);
            }

            foreach (var file in files.DistinctBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase).Where(f => pattern.IsMatch(f.FullPath)))
            {
                apparent += file.Size;
                reclaimable += file.IsSharedByHardlink || file.LinkCount == 0 ? 0 : file.Size;
                newest = Max(newest, file.LastWriteUtc);
                locations.Add(file.FullPath);
            }
        }

        return (apparent, reclaimable, locations, newest);
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}
