using DiskDoctor.Domain.Common;

namespace DiskDoctor.Domain.Scanning;

/// <summary>A path that no longer exists, with its size when known (e.g. from the cleanup result).</summary>
public sealed record RemovedPath(string Path, long? KnownBytes = null);

/// <summary>
/// Keeps a finished scan in step with deletions (by DiskDoctor or by another program) without a rescan:
/// removed folders and files leave the tree, the large-file list and every rolled-up total.
/// Must be called from a single thread; readers on other threads keep seeing consistent lists (copy-on-write).
/// </summary>
public static class ScanPruner
{
    /// <summary>Returns the scan without the given paths, or the same instance when nothing in it changed.</summary>
    public static ScanResult Prune(ScanResult scan, IEnumerable<RemovedPath> removed)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(removed);

        var gone = new List<string>();
        foreach (var item in removed)
        {
            var path = WinPath.Normalize(item.Path);
            if (path is not null && WinPath.IsSameOrUnder(path, scan.Root.FullPath) && !WinPath.AreSame(path, scan.Root.FullPath)
                && (RemoveDirectory(scan, path) || RemoveFile(scan, path, item.KnownBytes)))
            {
                gone.Add(path);
            }
        }

        if (gone.Count == 0)
        {
            return scan;
        }

        var large = scan.LargeFiles.Where(f => !gone.Any(g => WinPath.IsSameOrUnder(f.FullPath, g))).ToList();
        return scan with { LargeFiles = large };
    }

    private static bool RemoveDirectory(ScanResult scan, string path)
    {
        var node = scan.Find(path);
        if (node?.Parent is not { } parent)
        {
            return false;
        }

        Subtract(parent, node.ApparentBytes, node.ReclaimableBytes, node.FileCount, node.KindBytes);
        parent.RemoveChild(node);
        return true;
    }

    private static bool RemoveFile(ScanResult scan, string path, long? knownBytes)
    {
        var name = WinPath.GetName(path);
        if (WinPath.GetParent(path) is not { } parentPath || scan.Find(parentPath) is not { } node)
        {
            return false;
        }

        var top = node.TopFiles.FirstOrDefault(f => WinPath.AreSame(f.Name, name));
        long bytes, reclaimable;
        if (top is not null)
        {
            bytes = top.Size;
            reclaimable = top.LinkCount == 1 ? top.Size : 0;
            node.RemoveTopFile(top);
        }
        else if (knownBytes is { } known && known > 0 && node.OtherFilesCount > 0)
        {
            // Not individually listed: only the "other files" aggregate can be adjusted, and only when the size is known.
            bytes = Math.Min(known, node.OtherFilesBytes);
            reclaimable = Math.Min(bytes, node.OwnReclaimableBytes);
            node.OtherFilesCount--;
            node.OtherFilesBytes -= bytes;
        }
        else
        {
            return scan.LargeFiles.Any(f => WinPath.AreSame(f.FullPath, path)); // still drop it from the large-file list
        }

        node.OwnApparentBytes = Math.Max(0, node.OwnApparentBytes - bytes);
        node.OwnReclaimableBytes = Math.Max(0, node.OwnReclaimableBytes - reclaimable);
        node.OwnFileCount = Math.Max(0, node.OwnFileCount - 1);
        var kinds = new long[ContentKinds.Count];
        kinds[(int)ContentKinds.Classify(name)] = bytes;
        Subtract(node, bytes, reclaimable, 1, kinds);
        return true;
    }

    /// <summary>Subtracts from <paramref name="from"/> and every ancestor (rolled-up totals).</summary>
    private static void Subtract(ScanNode from, long apparent, long reclaimable, long files, IReadOnlyList<long> kindBytes)
    {
        for (var n = from; n is not null; n = n.Parent)
        {
            n.ApparentBytes = Math.Max(0, n.ApparentBytes - apparent);
            n.ReclaimableBytes = Math.Max(0, n.ReclaimableBytes - reclaimable);
            n.FileCount = Math.Max(0, n.FileCount - files);
            var kinds = n.KindBytesMutable;
            for (var k = 0; k < kinds.Length; k++)
            {
                kinds[k] = Math.Max(0, kinds[k] - kindBytes[k]);
            }
        }
    }
}
