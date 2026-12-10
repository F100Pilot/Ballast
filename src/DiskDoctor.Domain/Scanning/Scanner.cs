using System.Collections.Concurrent;
using System.Threading.Channels;

using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;

namespace DiskDoctor.Domain.Scanning;

/// <summary>
/// Parallel directory-size scanner (ADR-0003).
/// - Never follows nor counts name-surrogate reparse points (junctions, symlinks, mount points).
/// - Skips cloud-only files without opening them.
/// - Counts hardlinked files once (apparent) and never as reclaimable.
/// </summary>
public sealed class Scanner
{
    private readonly IDirectoryReader _reader;
    private readonly IFileIdentityProvider _identity;
    private readonly TimeProvider _time;

    public Scanner(IDirectoryReader reader, IFileIdentityProvider identity, TimeProvider time)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _identity = identity ?? throw new ArgumentNullException(nameof(identity));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public async Task<ScanResult> ScanAsync(
        string rootPath,
        ScanOptions options,
        ScanProgress? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var root = WinPath.Normalize(rootPath) ?? throw new ArgumentException("Root must be an absolute path.", nameof(rootPath));
        progress ??= new ScanProgress();
        var started = _time.GetUtcNow().UtcDateTime;

        var context = new ScanContext(options, progress);
        var rootNode = new ScanNode(root, null, DateTime.MinValue);
        var channel = Channel.CreateUnbounded<ScanNode>(new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });
        var pending = 1;
        channel.Writer.TryWrite(rootNode);

        void Enqueue(ScanNode child)
        {
            Interlocked.Increment(ref pending);
            channel.Writer.TryWrite(child);
        }

        async Task WorkerAsync()
        {
            await foreach (var node in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    ProcessDirectory(node, context, Enqueue, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    channel.Writer.TryComplete(ex);
                    throw;
                }
                finally
                {
                    if (Interlocked.Decrement(ref pending) == 0)
                    {
                        channel.Writer.TryComplete();
                    }
                }
            }
        }

        var status = ScanStatus.Completed;
        try
        {
            var workers = Enumerable.Range(0, Math.Max(1, options.DegreeOfParallelism))
                .Select(_ => Task.Run(WorkerAsync, cancellationToken))
                .ToArray();
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = ScanStatus.Cancelled;
        }

        RollUp(rootNode);
        var largeFiles = context.LargeFiles.OrderByDescending(f => f.Size).ToList();
        return new ScanResult(rootNode, largeFiles, started, _time.GetUtcNow().UtcDateTime, status)
        {
            DuplicateHardlinkBytes = Interlocked.Read(ref context.DuplicateHardlinkBytes),
        };
    }

    private void ProcessDirectory(ScanNode node, ScanContext context, Action<ScanNode> enqueue, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        context.Progress.AddDirectory(node.FullPath);

        var top = new PriorityQueue<FileItem, long>();
        var topLimit = context.Options.TopFilesPerDirectory;
        long ownApparent = 0, ownReclaimable = 0, ownCount = 0, otherCount = 0, otherBytes = 0;
        long cloud = 0, links = 0, unknown = 0, pendingFiles = 0, pendingBytes = 0;
        var newest = node.LastWriteUtc;
        var children = new List<ScanNode>();
        var kinds = node.KindBytesMutable;

        try
        {
            foreach (var entry in _reader.Enumerate(node.FullPath))
            {
                if (entry.IsLink)
                {
                    links++;
                    continue;
                }

                if (entry.LastWriteUtc > newest)
                {
                    newest = entry.LastWriteUtc;
                }

                if (entry.IsDirectory)
                {
                    if (node.Depth + 1 <= context.Options.MaxDepth)
                    {
                        children.Add(node.AddChild(WinPath.Combine(node.FullPath, entry.Name), entry.LastWriteUtc));
                    }

                    continue;
                }

                if (entry.IsCloudOnly)
                {
                    cloud++;
                    continue;
                }

                var identity = _identity.TryGet(WinPath.Combine(node.FullPath, entry.Name));
                var linkCount = identity?.LinkCount ?? 0;
                if (identity is { LinkCount: > 1 } id && !context.SeenHardlinks.TryAdd((id.VolumeSerial, id.FileId), 0))
                {
                    // Second name of a physical file already seen: folders still show it (deterministic),
                    // but the scan total counts each physical file once (US-2.4).
                    Interlocked.Add(ref context.DuplicateHardlinkBytes, entry.Length);
                }

                ownApparent += entry.Length;
                kinds[(int)ContentKinds.Classify(entry.Name)] += entry.Length;

                if (identity is null)
                {
                    unknown++; // conservative: unknown identity is never reported as reclaimable
                }
                else if (identity.Value.LinkCount == 1)
                {
                    ownReclaimable += entry.Length;
                }

                ownCount++;
                var isLarge = entry.Length >= context.Options.LargeFileCollectionThreshold;
                var entersTop = topLimit > 0 && (top.Count < topLimit || (top.TryPeek(out _, out var smallest) && entry.Length > smallest));
                if (isLarge || entersTop)
                {
                    // Allocate only for files that are kept (top N of the directory or globally large).
                    var item = new FileItem(node.FullPath, entry.Name, entry.Length, entry.LastWriteUtc, linkCount);
                    if (isLarge)
                    {
                        context.LargeFiles.Add(item);
                    }

                    if (entersTop)
                    {
                        if (top.Count >= topLimit)
                        {
                            var evicted = top.Dequeue();
                            otherCount++;
                            otherBytes += evicted.Size;
                        }

                        top.Enqueue(item, item.Size);
                    }
                    else
                    {
                        otherCount++;
                        otherBytes += entry.Length;
                    }
                }
                else
                {
                    otherCount++;
                    otherBytes += entry.Length;
                }

                pendingFiles++;
                pendingBytes += entry.Length;
                if (pendingFiles == 1000)
                {
                    context.Progress.AddFiles(pendingFiles, pendingBytes);
                    pendingFiles = 0;
                    pendingBytes = 0;
                    ct.ThrowIfCancellationRequested();
                }
            }
        }
        catch (DirectoryReadException ex)
        {
            node.IsAccessDenied = ex.Error == DirectoryReadError.AccessDenied;
            node.AccessDeniedCount = node.IsAccessDenied ? 1 : 0;
        }

        context.Progress.AddFiles(pendingFiles, pendingBytes);

        var topList = new List<FileItem>(top.Count);
        while (top.TryDequeue(out var f, out _))
        {
            topList.Add(f);
        }

        topList.Reverse();
        node.SetTopFiles(topList);
        node.OwnApparentBytes = ownApparent;
        node.OwnReclaimableBytes = ownReclaimable;
        node.OwnFileCount = ownCount;
        node.OtherFilesCount = otherCount;
        node.OtherFilesBytes = otherBytes;
        node.CloudOnlySkipped = cloud;
        node.LinksSkipped = links;
        node.IdentityUnknownCount = unknown;
        node.LastWriteUtc = newest;

        foreach (var child in children)
        {
            enqueue(child);
        }
    }

    /// <summary>Post-order roll-up without recursion (depth can be large).</summary>
    private static void RollUp(ScanNode root)
    {
        var order = new List<ScanNode>();
        var stack = new Stack<ScanNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            order.Add(n);
            foreach (var c in n.Children)
            {
                stack.Push(c);
            }
        }

        for (var i = order.Count - 1; i >= 0; i--)
        {
            var n = order[i];
            long apparent = n.OwnApparentBytes, reclaimable = n.OwnReclaimableBytes, files = n.OwnFileCount;
            long cloud = n.CloudOnlySkipped, links = n.LinksSkipped, denied = n.IsAccessDenied ? 1 : 0, unknown = n.IdentityUnknownCount;
            var newest = n.LastWriteUtc;
            var kinds = n.KindBytesMutable;
            foreach (var c in n.Children)
            {
                var childKinds = c.KindBytesMutable;
                for (var k = 0; k < kinds.Length; k++)
                {
                    kinds[k] += childKinds[k];
                }

                apparent += c.ApparentBytes;
                reclaimable += c.ReclaimableBytes;
                files += c.FileCount;
                cloud += c.CloudOnlySkipped;
                links += c.LinksSkipped;
                denied += c.AccessDeniedCount;
                unknown += c.IdentityUnknownCount;
                if (c.LastWriteUtc > newest)
                {
                    newest = c.LastWriteUtc;
                }
            }

            n.ApparentBytes = apparent;
            n.ReclaimableBytes = reclaimable;
            n.FileCount = files;
            n.CloudOnlySkipped = cloud;
            n.LinksSkipped = links;
            n.AccessDeniedCount = denied;
            n.IdentityUnknownCount = unknown;
            n.LastWriteUtc = newest;
            n.SortChildren();
        }
    }

    private sealed class ScanContext(ScanOptions options, ScanProgress progress)
    {
        public ScanOptions Options { get; } = options;

        public ScanProgress Progress { get; } = progress;

        public ConcurrentDictionary<(ulong Volume, UInt128 FileId), byte> SeenHardlinks { get; } = new();

        public ConcurrentBag<FileItem> LargeFiles { get; } = [];

#pragma warning disable CA1051 // field required for Interlocked
        public long DuplicateHardlinkBytes;
#pragma warning restore CA1051
    }
}
