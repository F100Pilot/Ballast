namespace DiskDoctor.Domain.Scanning;

public sealed record ScanOptions
{
    /// <summary>Files kept per directory for the "top N per level" view; the rest is aggregated.</summary>
    public int TopFilesPerDirectory { get; init; } = 20;

    /// <summary>Files at or above this size are collected globally (large files, snapshots).</summary>
    public long LargeFileCollectionThreshold { get; init; } = 100L * 1024 * 1024;

    /// <summary>Defense in depth against pathological trees (ADR-0003).</summary>
    public int MaxDepth { get; init; } = 1024;

    /// <summary>Capped so a scan never saturates the machine: beyond ~8 workers an SSD gains little and the UI suffers.</summary>
    public int DegreeOfParallelism { get; init; } = Math.Clamp(Environment.ProcessorCount, 2, 8);
}

/// <summary>
/// A file kept in a node's top-N list or in the global large-file list. Stores the directory path (shared with
/// its node, no copy) and the name, so millions of kept files do not each own a full path string.
/// </summary>
public sealed record FileItem(string DirectoryPath, string Name, long Size, DateTime LastWriteUtc, uint LinkCount)
{
    public string FullPath => Common.WinPath.Combine(DirectoryPath, Name);

    public bool IsSharedByHardlink => LinkCount > 1;
}

/// <summary>Live progress counters. Written by workers, polled by the UI.</summary>
public sealed class ScanProgress
{
    private long _files;
    private long _directories;
    private long _bytes;
    private string _currentPath = string.Empty;

    public long FilesScanned => Interlocked.Read(ref _files);

    public long DirectoriesScanned => Interlocked.Read(ref _directories);

    public long BytesScanned => Interlocked.Read(ref _bytes);

    public string CurrentPath => Volatile.Read(ref _currentPath);

    internal void AddDirectory(string path)
    {
        Interlocked.Increment(ref _directories);
        Volatile.Write(ref _currentPath, path);
    }

    internal void AddFiles(long count, long bytes)
    {
        Interlocked.Add(ref _files, count);
        Interlocked.Add(ref _bytes, bytes);
    }
}

public enum ScanStatus
{
    Completed,
    Cancelled,
}

public sealed record ScanResult(
    ScanNode Root,
    IReadOnlyList<FileItem> LargeFiles,
    DateTime StartedUtc,
    DateTime FinishedUtc,
    ScanStatus Status)
{
    public bool IsComplete => Status == ScanStatus.Completed;

    /// <summary>Bytes of extra names of hardlinked files seen more than once inside the scan.</summary>
    public long DuplicateHardlinkBytes { get; init; }

    /// <summary>Apparent size of the scan with each physical file counted once (US-2.4).</summary>
    public long TotalApparentBytes => Root.ApparentBytes - DuplicateHardlinkBytes;

    /// <summary>Finds a node by normalized path (case-insensitive), or null.</summary>
    public ScanNode? Find(string normalizedPath)
    {
        if (!Common.WinPath.IsSameOrUnder(normalizedPath, Root.FullPath))
        {
            return null;
        }

        var node = Root;
        while (!Common.WinPath.AreSame(node.FullPath, normalizedPath))
        {
            var next = node.Children.FirstOrDefault(c => Common.WinPath.IsSameOrUnder(normalizedPath, c.FullPath));
            if (next is null)
            {
                return null;
            }

            node = next;
        }

        return node;
    }
}
