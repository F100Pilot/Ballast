using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;

namespace DiskDoctor.Domain.Duplicates;

public enum HashScope
{
    /// <summary>First and last 64 KiB: cheap filter before reading whole files.</summary>
    Partial,

    Full,
}

/// <summary>Port: content hash of a file (read-only, shared access). Null when the file cannot be read.</summary>
public interface IFileHasher
{
    string? Hash(string path, HashScope scope, CancellationToken cancellationToken);
}

public sealed record DuplicateFile(string Path, DateTime LastWriteUtc);

/// <summary>Files with identical content. Hardlinks to the same physical file are never reported as copies.</summary>
public sealed record DuplicateGroup(long Size, IReadOnlyList<DuplicateFile> Files)
{
    /// <summary>Space freed by keeping one copy.</summary>
    public long WastedBytes => Size * (Files.Count - 1);
}

public sealed class DuplicateProgress
{
    private long _files;
    private long _hashedBytes;

    public long FilesSeen => Interlocked.Read(ref _files);

    public long BytesHashed => Interlocked.Read(ref _hashedBytes);

    internal void AddFile() => Interlocked.Increment(ref _files);

    internal void AddHashed(long bytes) => Interlocked.Add(ref _hashedBytes, bytes);
}

/// <summary>
/// Finds duplicate files under one folder, from cheap to expensive: same size → same partial hash → same full hash.
/// Skips links (never followed), cloud-only placeholders (reading would download them) and files below the minimum size.
/// It only reports; deletion goes through the normal cleanup wizard, one copy at a time.
/// </summary>
public sealed class DuplicateFinder(IDirectoryReader reader, IFileIdentityProvider identity, IFileHasher hasher)
{
    public const long DefaultMinimumBytes = 1024 * 1024;

    public IReadOnlyList<DuplicateGroup> Find(string root, long minimumBytes, DuplicateProgress? progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        var bySize = new Dictionary<long, List<DuplicateFile>>();
        var pending = new Stack<string>();
        pending.Push(WinPath.Normalize(root) ?? root);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            IEnumerable<FsEntry> entries;
            try
            {
                entries = reader.Enumerate(dir).ToList();
            }
            catch (DirectoryReadException)
            {
                continue; // no access: nothing to compare there
            }

            foreach (var e in entries)
            {
                if (e.IsLink || e.IsCloudOnly)
                {
                    continue;
                }

                var path = WinPath.Combine(dir, e.Name);
                if (e.IsDirectory)
                {
                    pending.Push(path);
                    continue;
                }

                progress?.AddFile();
                if (e.Length < minimumBytes)
                {
                    continue;
                }

                if (!bySize.TryGetValue(e.Length, out var list))
                {
                    bySize[e.Length] = list = [];
                }

                list.Add(new DuplicateFile(path, e.LastWriteUtc));
            }
        }

        var groups = new List<DuplicateGroup>();
        foreach (var (size, sameSize) in bySize.Where(kv => kv.Value.Count > 1).OrderByDescending(kv => kv.Key))
        {
            var physical = DistinctPhysical(sameSize);
            if (physical.Count < 2)
            {
                continue;
            }

            foreach (var partial in GroupByHash(physical, HashScope.Partial, size, progress, cancellationToken))
            {
                var exact = size <= 128 * 1024
                    ? [partial] // the partial hash already covered the whole file
                    : GroupByHash(partial, HashScope.Full, size, progress, cancellationToken);
                groups.AddRange(exact.Select(g => new DuplicateGroup(size, [.. g.OrderBy(f => f.LastWriteUtc).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase)])));
            }
        }

        return [.. groups.OrderByDescending(g => g.WastedBytes)];
    }

    /// <summary>Keeps one name per physical file: extra hardlinks share the data and free nothing.</summary>
    private List<DuplicateFile> DistinctPhysical(List<DuplicateFile> files)
    {
        var seen = new HashSet<(ulong, UInt128)>();
        var result = new List<DuplicateFile>();
        foreach (var f in files)
        {
            var id = identity.TryGet(f.Path);
            if (id is null)
            {
                continue; // unknown identity: cannot rule out a hardlink, so never offered as a copy
            }

            if (seen.Add((id.Value.VolumeSerial, id.Value.FileId)))
            {
                result.Add(f);
            }
        }

        return result;
    }

    private List<List<DuplicateFile>> GroupByHash(List<DuplicateFile> files, HashScope scope, long size, DuplicateProgress? progress, CancellationToken ct)
    {
        var byHash = new Dictionary<string, List<DuplicateFile>>(StringComparer.Ordinal);
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            var hash = hasher.Hash(f.Path, scope, ct);
            progress?.AddHashed(scope == HashScope.Full ? size : Math.Min(size, 128 * 1024));
            if (hash is null)
            {
                continue;
            }

            if (!byHash.TryGetValue(hash, out var list))
            {
                byHash[hash] = list = [];
            }

            list.Add(f);
        }

        return [.. byHash.Values.Where(l => l.Count > 1)];
    }
}
