using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.Domain.Visualization;

public sealed record UsageSlice(UsageGroup Group, long Bytes);

/// <summary>
/// Composition of a drive by group for the donut and block map (US-10.1). Directories matched by a rule
/// take the rule's group; the remainder falls back to path heuristics. Used space that the scan could not
/// see (system metadata, shadow copies, access denied) is reported as Unaccounted, never hidden.
/// </summary>
public static class UsageBreakdown
{
    public static IReadOnlyList<UsageSlice> Compute(ScanResult scan, RuleMatcher matcher, ISystemEnvironment environment, long totalBytes, long freeBytes)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(matcher);
        ArgumentNullException.ThrowIfNull(environment);
        var sums = Enum.GetValues<UsageGroup>().ToDictionary(g => g, _ => 0L);
        var profile = WinPath.Normalize(environment.GetVariable("USERPROFILE"));
        var users = (profile is null ? null : WinPath.GetParent(profile)) ?? @"C:\Users";
        var programData = WinPath.Normalize(environment.GetVariable("ProgramData"));

        UsageGroup Fallback(string path)
        {
            if (WinPath.IsSameOrUnder(path, users))
            {
                return UsageGroup.Personal;
            }

            return programData is not null && WinPath.IsSameOrUnder(path, programData) ? UsageGroup.Apps : UsageGroup.Other;
        }

        var stack = new Stack<(ScanNode Node, UsageGroup? Inherited)>();
        stack.Push((scan.Root, null));
        while (stack.Count > 0)
        {
            var (node, inherited) = stack.Pop();
            var group = matcher.MatchForTree(node.FullPath)?.Group ?? inherited;
            if (group is not null)
            {
                // Files with their own rule (e.g. .vhdx inside a personal folder) are reassigned.
                var reassigned = 0L;
                foreach (var file in node.TopFiles)
                {
                    if (matcher.Match(file.FullPath, isDirectory: false) is { } fileRule && fileRule.Group != group)
                    {
                        sums[fileRule.Group] += file.Size;
                        reassigned += file.Size;
                    }
                }

                sums[group.Value] += node.OwnApparentBytes - reassigned;
            }
            else
            {
                var own = node.OwnApparentBytes;
                foreach (var file in node.TopFiles)
                {
                    if (matcher.Match(file.FullPath, isDirectory: false) is { } fileRule)
                    {
                        sums[fileRule.Group] += file.Size;
                        own -= file.Size;
                    }
                }

                sums[Fallback(node.FullPath)] += own;
            }

            foreach (var child in node.Children)
            {
                stack.Push((child, group));
            }
        }

        var scanned = sums.Values.Sum() - scan.DuplicateHardlinkBytes;
        var used = Math.Max(0, totalBytes - freeBytes);
        sums[UsageGroup.Unaccounted] = Math.Max(0, used - scanned);
        sums[UsageGroup.Free] = Math.Max(0, freeBytes);
        return sums.Where(kv => kv.Value > 0).Select(kv => new UsageSlice(kv.Key, kv.Value)).OrderBy(s => s.Group).ToList();
    }
}
