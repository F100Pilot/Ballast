using DiskDoctor.Domain.Common;

namespace DiskDoctor.Domain.Scanning;

/// <summary>
/// A directory in the size tree. During a scan each node is mutated only by the worker that
/// processes it; totals are rolled up after all workers finish.
/// </summary>
public sealed class ScanNode
{
    private List<ScanNode> _children = [];
    private List<FileItem> _topFiles = [];
    private readonly long[] _kindBytes = new long[ContentKinds.Count];

    public ScanNode(string fullPath, ScanNode? parent, DateTime lastWriteUtc)
    {
        FullPath = fullPath;
        Parent = parent;
        Depth = parent is null ? 0 : parent.Depth + 1;
        LastWriteUtc = lastWriteUtc;
    }

    public string FullPath { get; }

    public string Name => WinPath.IsRoot(FullPath) ? FullPath : WinPath.GetName(FullPath);

    public ScanNode? Parent { get; }

    public int Depth { get; }

    public IReadOnlyList<ScanNode> Children => _children;

    /// <summary>Largest files directly in this directory, by size descending.</summary>
    public IReadOnlyList<FileItem> TopFiles => _topFiles;

    /// <summary>Files directly in this directory that are not in <see cref="TopFiles"/>.</summary>
    public long OtherFilesCount { get; internal set; }

    public long OtherFilesBytes { get; internal set; }

    // Own (direct files only).
    public long OwnApparentBytes { get; internal set; }

    public long OwnReclaimableBytes { get; internal set; }

    public long OwnFileCount { get; internal set; }

    // Rolled up (this directory and all descendants).
    public long ApparentBytes { get; internal set; }

    public long ReclaimableBytes { get; internal set; }

    public long FileCount { get; internal set; }

    public long CloudOnlySkipped { get; internal set; }

    public long LinksSkipped { get; internal set; }

    public long AccessDeniedCount { get; internal set; }

    public long IdentityUnknownCount { get; internal set; }

    /// <summary>Most recent modification of anything inside (rolled up).</summary>
    public DateTime LastWriteUtc { get; internal set; }

    public bool IsAccessDenied { get; internal set; }

    /// <summary>Bytes per <see cref="ContentKind"/> (rolled up), for colouring by type.</summary>
    public IReadOnlyList<long> KindBytes => _kindBytes;

    public ContentKind DominantKind => ContentKinds.Dominant(_kindBytes);

    internal long[] KindBytesMutable => _kindBytes;

    internal ScanNode AddChild(string fullPath, DateTime lastWriteUtc)
    {
        var child = new ScanNode(fullPath, this, lastWriteUtc);
        _children.Add(child);
        return child;
    }

    internal void SetTopFiles(List<FileItem> files) => _topFiles = files;

    // Copy-on-write so readers enumerating the old list (e.g. a breakdown on a worker thread) never see it change.
    internal void RemoveChild(ScanNode child) => _children = _children.Where(c => !ReferenceEquals(c, child)).ToList();

    internal void RemoveTopFile(FileItem file) => _topFiles = _topFiles.Where(f => !ReferenceEquals(f, file)).ToList();

    internal void SortChildren() => _children.Sort((a, b) => b.ApparentBytes.CompareTo(a.ApparentBytes));
}
