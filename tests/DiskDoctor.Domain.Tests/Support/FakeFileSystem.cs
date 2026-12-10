using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;

namespace DiskDoctor.Domain.Tests.Support;

/// <summary>
/// In-memory Windows-like filesystem. Junctions are *really* followed by <see cref="Enumerate"/>,
/// so a scanner that followed them would loop forever (that is what the critical test detects).
/// </summary>
internal sealed class FakeFileSystem : IDirectoryReader, IFileIdentityProvider
{
    private static readonly DateTime DefaultTime = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly Dictionary<string, Node> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _denied = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _identityFailures = new(StringComparer.OrdinalIgnoreCase);
    private ulong _nextId = 1;

    public int EnumerateCalls { get; private set; }

    public int IdentityCalls { get; private set; }

    public FakeFileSystem AddDirectory(string path, DateTime? modified = null, uint extraAttributes = 0, uint reparseTag = 0)
    {
        var p = N(path);
        EnsureParent(p);
        _nodes[p] = new Node(p, FileAttributeBits.Directory | extraAttributes, 0, modified ?? DefaultTime, reparseTag, 0, null);
        return this;
    }

    public FakeFileSystem AddFile(string path, long size, DateTime? modified = null, uint attributes = 0, uint reparseTag = 0)
    {
        var p = N(path);
        EnsureParent(p);
        _nodes[p] = new Node(p, attributes, size, modified ?? DefaultTime, reparseTag, _nextId++, null);
        return this;
    }

    public FakeFileSystem AddHardLink(string newPath, string existingPath)
    {
        var existing = _nodes[N(existingPath)];
        var p = N(newPath);
        EnsureParent(p);
        _nodes[p] = existing with { Path = p };
        return this;
    }

    public FakeFileSystem AddJunction(string path, string target)
    {
        var p = N(path);
        EnsureParent(p);
        _nodes[p] = new Node(p, FileAttributeBits.Directory | FileAttributeBits.ReparsePoint, 0, DefaultTime, ReparseTags.MountPoint, 0, N(target));
        return this;
    }

    public FakeFileSystem AddFileSymlink(string path, string target)
    {
        var p = N(path);
        EnsureParent(p);
        _nodes[p] = new Node(p, FileAttributeBits.ReparsePoint, 0, DefaultTime, ReparseTags.Symlink, 0, N(target));
        return this;
    }

    public FakeFileSystem Deny(string path)
    {
        _denied.Add(N(path));
        return this;
    }

    public FakeFileSystem FailIdentity(string path)
    {
        _identityFailures.Add(N(path));
        return this;
    }

    public bool Exists(string path) => _nodes.ContainsKey(N(path));

    public void Remove(string path)
    {
        var p = N(path);
        foreach (var key in _nodes.Keys.Where(k => WinPath.IsSameOrUnder(k, p)).ToList())
        {
            _nodes.Remove(key);
        }
    }

    public IEnumerable<FsEntry> Enumerate(string directoryPath)
    {
        EnumerateCalls++;
        var p = Resolve(N(directoryPath));
        if (_denied.Contains(p))
        {
            throw new DirectoryReadException(p, DirectoryReadError.AccessDenied, 5);
        }

        if (!_nodes.TryGetValue(p, out var dir) || (dir.Attributes & FileAttributeBits.Directory) == 0)
        {
            throw new DirectoryReadException(p, DirectoryReadError.NotFound, 3);
        }

        return _nodes.Values
            .Where(n => WinPath.GetParent(n.Path) is { } parent && WinPath.AreSame(parent, p))
            .Select(n => n.ToEntry())
            .ToList();
    }

    public FsEntry? GetEntry(string path) => _nodes.TryGetValue(N(path), out var n) ? n.ToEntry() : null;

    public FileIdentity? TryGet(string filePath)
    {
        IdentityCalls++;
        var p = Resolve(N(filePath));
        if (_identityFailures.Contains(p) || !_nodes.TryGetValue(p, out var node))
        {
            return null;
        }

        var links = (uint)_nodes.Values.Count(n => n.PhysicalId == node.PhysicalId && n.PhysicalId != 0);
        return new FileIdentity(links, 42, node.PhysicalId);
    }

    /// <summary>Follows junctions in any prefix of the path (what the real OS does).</summary>
    private string Resolve(string path)
    {
        for (var guard = 0; guard < 64; guard++)
        {
            var changed = false;
            foreach (var j in _nodes.Values.Where(n => n.Target is not null))
            {
                if (WinPath.IsSameOrUnder(path, j.Path) && (j.Attributes & FileAttributeBits.Directory) != 0)
                {
                    path = j.Target + path[j.Path.Length..];
                    path = WinPath.Normalize(path)!;
                    changed = true;
                    break;
                }
            }

            if (!changed)
            {
                return path;
            }
        }

        return path;
    }

    private void EnsureParent(string path)
    {
        var parent = WinPath.GetParent(path);
        if (parent is not null && !_nodes.ContainsKey(parent))
        {
            AddDirectory(parent);
        }
    }

    private static string N(string p) => WinPath.Normalize(p) ?? throw new ArgumentException(p);

    private sealed record Node(string Path, uint Attributes, long Size, DateTime Modified, uint Tag, ulong PhysicalId, string? Target)
    {
        public FsEntry ToEntry() => new(WinPath.IsRoot(Path) ? Path : WinPath.GetName(Path), Attributes, Size, Modified, Tag);
    }
}

internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public ManualTimeProvider()
        : this(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero))
    {
    }

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

internal sealed class FakeEnvironment : ISystemEnvironment
{
    private readonly Dictionary<string, string> _vars = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WINDIR"] = @"C:\Windows",
        ["SystemRoot"] = @"C:\Windows",
        ["ProgramFiles"] = @"C:\Program Files",
        ["ProgramFiles(x86)"] = @"C:\Program Files (x86)",
        ["ProgramW6432"] = @"C:\Program Files",
        ["ProgramData"] = @"C:\ProgramData",
        ["USERPROFILE"] = @"C:\Users\paulo",
        ["LOCALAPPDATA"] = @"C:\Users\paulo\AppData\Local",
        ["APPDATA"] = @"C:\Users\paulo\AppData\Roaming",
        ["TEMP"] = @"C:\Users\paulo\AppData\Local\Temp",
        ["SystemDrive"] = "C:",
    };

    public IReadOnlyList<string> FixedDriveRoots { get; set; } = [@"C:\", @"D:\"];

    public FakeEnvironment Set(string name, string? value)
    {
        if (value is null)
        {
            _vars.Remove(name);
        }
        else
        {
            _vars[name] = value;
        }

        return this;
    }

    public string? GetVariable(string name) => _vars.TryGetValue(name, out var v) ? v : null;
}
