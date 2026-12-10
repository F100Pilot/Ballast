using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.Domain.Snapshots;

public sealed record SnapshotHeader(
    long Id,
    string Root,
    DateTime StartedUtc,
    DateTime FinishedUtc,
    long FileCount,
    long ApparentBytes,
    long ReclaimableBytes,
    long CloudOnlySkipped,
    long AccessDeniedCount,
    string AppVersion,
    string RulesVersion);

public sealed record FolderSize(string Path, int Depth, long ApparentBytes, long ReclaimableBytes, long FileCount);

public sealed record LargeFileRecord(string Path, long SizeBytes, DateTime ModifiedUtc, uint LinkCount);

public sealed record DriveSample(DateTime CapturedUtc, string Drive, long TotalBytes, long FreeBytes)
{
    public double FreeFraction => TotalBytes <= 0 ? 0 : (double)FreeBytes / TotalBytes;
}

public sealed record SnapshotData(SnapshotHeader Header, IReadOnlyList<FolderSize> Folders, IReadOnlyList<LargeFileRecord> LargeFiles, IReadOnlyList<DriveSample> Drives);

/// <summary>Port: snapshot persistence (ADR-0006).</summary>
public interface ISnapshotStore
{
    long Save(SnapshotData snapshot);

    IReadOnlyList<SnapshotHeader> ListSnapshots(string? root = null);

    IReadOnlyList<FolderSize> LoadFolders(long snapshotId);

    IReadOnlyList<LargeFileRecord> LoadLargeFiles(long snapshotId);

    void SaveDriveSamples(IReadOnlyList<DriveSample> samples, long? snapshotId = null);

    IReadOnlyList<DriveSample> LoadDriveSamples(string? drive = null);
}

public static class SnapshotBuilder
{
    public const int DefaultMaxDepth = 6;
    public const long DefaultLargeFileThreshold = 100L * 1024 * 1024;

    /// <summary>Builds a snapshot from a completed scan. Cancelled scans are never persisted (US-2.5).</summary>
    public static SnapshotData FromScan(
        ScanResult scan,
        IReadOnlyList<DriveSample> drives,
        string appVersion,
        string rulesVersion,
        int maxDepth = DefaultMaxDepth,
        long largeFileThreshold = DefaultLargeFileThreshold)
    {
        ArgumentNullException.ThrowIfNull(scan);
        if (!scan.IsComplete)
        {
            throw new InvalidOperationException("Incomplete scans cannot be saved as snapshots.");
        }

        var root = scan.Root;
        var folders = new List<FolderSize>();
        var stack = new Stack<ScanNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            var relativeDepth = node.Depth;
            folders.Add(new FolderSize(node.FullPath, relativeDepth, node.ApparentBytes, node.ReclaimableBytes, node.FileCount));
            if (relativeDepth < maxDepth)
            {
                foreach (var child in node.Children)
                {
                    stack.Push(child);
                }
            }
        }

        var large = scan.LargeFiles
            .Where(f => f.Size >= largeFileThreshold)
            .Select(f => new LargeFileRecord(f.FullPath, f.Size, f.LastWriteUtc, f.LinkCount))
            .ToList();

        var header = new SnapshotHeader(
            0, root.FullPath, scan.StartedUtc, scan.FinishedUtc, root.FileCount, scan.TotalApparentBytes, root.ReclaimableBytes,
            root.CloudOnlySkipped, root.AccessDeniedCount, appVersion, rulesVersion);
        return new SnapshotData(header, folders, large, drives);
    }
}

public enum ChangeKind
{
    Changed,
    New,
    Removed,
}

public sealed record FolderDelta(string Path, long OldBytes, long NewBytes, ChangeKind Kind)
{
    public long DeltaBytes => NewBytes - OldBytes;
}

public sealed record SnapshotComparison(IReadOnlyList<FolderDelta> TopChanges, IReadOnlyList<LargeFileRecord> NewLargeFiles, long TotalDeltaBytes);

/// <summary>
/// Compares two snapshots (US-4.2). To avoid listing every ancestor of a growing folder, a folder is
/// reported only where growth concentrates: when no single child explains ≥ 80% of its delta.
/// </summary>
public static class SnapshotDiff
{
    public const double ConcentrationThreshold = 0.8;

    public static SnapshotComparison Compare(
        IReadOnlyList<FolderSize> older,
        IReadOnlyList<FolderSize> newer,
        IReadOnlyList<LargeFileRecord> olderLarge,
        IReadOnlyList<LargeFileRecord> newerLarge,
        int top = 20)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);
        ArgumentNullException.ThrowIfNull(olderLarge);
        ArgumentNullException.ThrowIfNull(newerLarge);

        var oldMap = older.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var newMap = newer.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var deltas = new Dictionary<string, FolderDelta>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in oldMap.Keys.Union(newMap.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var o = oldMap.GetValueOrDefault(path);
            var n = newMap.GetValueOrDefault(path);
            var kind = o is null ? ChangeKind.New : n is null ? ChangeKind.Removed : ChangeKind.Changed;
            deltas[path] = new FolderDelta(path, o?.ApparentBytes ?? 0, n?.ApparentBytes ?? 0, kind);
        }

        var childrenByParent = deltas.Values
            .Where(d => WinPath.GetParent(d.Path) is not null)
            .GroupBy(d => WinPath.GetParent(d.Path)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        bool IsConcentrationPoint(FolderDelta d)
        {
            if (d.DeltaBytes == 0)
            {
                return false;
            }

            if (!childrenByParent.TryGetValue(d.Path, out var children))
            {
                return true;
            }

            var sign = Math.Sign(d.DeltaBytes);
            var biggest = children.Where(c => Math.Sign(c.DeltaBytes) == sign).Select(c => Math.Abs(c.DeltaBytes)).DefaultIfEmpty(0).Max();
            return biggest < Math.Abs(d.DeltaBytes) * ConcentrationThreshold;
        }

        var topChanges = deltas.Values
            .Where(IsConcentrationPoint)
            .OrderByDescending(d => Math.Abs(d.DeltaBytes))
            .ThenBy(d => d.Path, StringComparer.OrdinalIgnoreCase)
            .Take(top)
            .ToList();

        var oldLargePaths = olderLarge.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newLarge = newerLarge.Where(f => !oldLargePaths.Contains(f.Path)).OrderByDescending(f => f.SizeBytes).ToList();

        var rootOld = older.Where(f => f.Depth == 0).Sum(f => f.ApparentBytes);
        var rootNew = newer.Where(f => f.Depth == 0).Sum(f => f.ApparentBytes);
        return new SnapshotComparison(topChanges, newLarge, rootNew - rootOld);
    }
}
