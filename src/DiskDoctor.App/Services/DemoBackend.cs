using System.IO;

using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Snapshots;

namespace DiskDoctor.App.Services;

/// <summary>
/// Demo mode (--demo) and UI screenshots: the real domain running on an in-memory disk that mirrors the
/// scenario in the PRD (uv 24 GB, pip 9 GB, a uvx process locking the uv cache...). Nothing touches the real disk.
/// </summary>
public static class DemoBackend
{
    private const long GB = 1024L * 1024 * 1024;
    private const long MB = 1024L * 1024;
    public const long DiskTotal = 953L * GB;

    public static Backend Create(TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var now = time.GetUtcNow().UtcDateTime;
        var fs = new InMemoryFileSystem();
        BuildDisk(fs, now);
        var env = new DemoEnvironment();
        var drives = new DemoDrives(fs);
        var store = new InMemorySnapshotStore();
        var commands = new DemoCommands(fs);
        var backend = new Backend(
            fs, fs, commands, new DemoLocks(), new DemoRecycler(fs), drives, drives, new DemoCanonicalizer(fs), store,
            new InMemoryActionLog(), env, time, new DemoScheduler(), RuleLoader.LoadEmbedded(), [],
            @"C:\Users\paulo\AppData\Local\DiskDoctor", @"C:\Users\paulo\AppData\Local\DiskDoctor\logs",
            Path.Combine(Path.GetTempPath(), "DiskDoctor-demo-reports"), IsDemo: true, SystemProbe: new DemoSystemProbe(), Archives: new DemoArchives(fs), Hasher: new DemoHasher());
        SeedHistory(backend, fs, now);
        return backend;
    }

    private static void BuildDisk(InMemoryFileSystem fs, DateTime now)
    {
        DateTime Ago(double days) => now.AddDays(-days);
        var u = @"C:\Users\paulo";
        var local = u + @"\AppData\Local";

        fs.Spread(@"C:\Windows\System32", 14 * GB, 40, "sys", Ago(20));
        fs.Spread(@"C:\Windows\WinSxS", 11 * GB, 30, "comp", Ago(35));
        fs.Spread(@"C:\Windows\Installer", 9 * GB, 18, "msi", Ago(60));
        fs.Spread(@"C:\Windows\SoftwareDistribution", 4 * GB, 12, "upd", Ago(9));
        fs.Spread(@"C:\Program Files\Microsoft Office", 6 * GB, 20, "dll", Ago(30));
        fs.Spread(@"C:\Program Files\Blender Foundation", 3 * GB, 12, "dll", Ago(80));
        fs.Spread(@"C:\Program Files\NVIDIA Corporation", 5 * GB, 14, "dll", Ago(15));
        fs.Spread(@"C:\Program Files\Docker", 4 * GB, 10, "bin", Ago(25));
        fs.Spread(@"C:\Program Files\JetBrains", 9 * GB, 30, "jar", Ago(40));
        fs.Spread(@"C:\Program Files\Steam\steamapps", 100 * GB, 14, "pak", Ago(100));
        fs.Spread(@"C:\Program Files (x86)\Microsoft Visual Studio", 18 * GB, 40, "dll", Ago(70));
        fs.Spread(@"C:\ProgramData\Package Cache", 11 * GB, 25, "msi", Ago(120));
        fs.Spread(@"C:\ProgramData\NVIDIA Corporation\Downloader", 6 * GB, 6, "exe", Ago(45));
        for (var i = 0; i < 3; i++)
        {
            fs.Add($@"C:\ProgramData\Microsoft\WDF\WudfHost.{4200 + i}.hdmp", (long)(1.2 * GB), Ago(30 + (i * 11)));
        }

        fs.Add(@"C:\pagefile.sys", 16 * GB, Ago(0.1));
        fs.Add(@"C:\hiberfil.sys", (long)(12.8 * GB), Ago(1));

        // Developer caches (uv is hardlinked into project venvs by default on Windows).
        fs.Spread(local + @"\uv\cache\wheels-v5", 14 * GB, 60, "whl", Ago(2), hardlinkedShare: 0.6);
        fs.Spread(local + @"\uv\cache\archive-v0", 8 * GB, 40, "pyd", Ago(1), hardlinkedShare: 0.55);
        fs.Spread(local + @"\uv\cache\builds-v0", 2 * GB, 10, "tmp", Ago(4));
        fs.Spread(local + @"\pip\Cache\http-v2", 6 * GB, 30, "body", Ago(12));
        fs.Spread(local + @"\pip\Cache\wheels", 3 * GB, 15, "whl", Ago(20));
        fs.Spread(local + @"\npm-cache\_cacache", 3 * GB, 30, "tgz", Ago(6));
        fs.Spread(u + @"\.cache\huggingface\hub\models--meta-llama--Llama-3.1-8B", 16 * GB, 4, "safetensors", Ago(3));
        fs.Spread(u + @"\.cache\huggingface\hub\models--stabilityai--sdxl", 13 * GB, 5, "safetensors", Ago(40));
        fs.Spread(u + @"\.cache\huggingface\hub\models--openai--whisper-large-v3", 12 * GB, 3, "safetensors", Ago(95));
        fs.Spread(u + @"\.cache\torch\hub\checkpoints", 6 * GB, 8, "pth", Ago(50));
        fs.Spread(u + @"\.nuget\packages", (long)(4.5 * GB), 80, "nupkg", Ago(10));
        fs.Spread(local + @"\Android\Sdk\system-images\android-34", 9 * GB, 4, "img", Ago(200));
        fs.Spread(local + @"\Android\Sdk\system-images\android-30", 9 * GB, 4, "img", Ago(400));

        // Temp and crash dumps.
        fs.Spread(local + @"\Temp\BlenderInstaller", (long)(1.4 * GB), 3, "msi", Ago(30));
        fs.Spread(local + @"\Temp\nvidia-driver-566", 3 * GB, 6, "exe", Ago(45));
        fs.Spread(local + @"\Temp\vs_setup", 2 * GB, 20, "cab", Ago(70));
        fs.Spread(local + @"\Temp\pip-build", 1 * GB, 8, "tmp", Ago(0.2));
        for (var i = 0; i < 4; i++)
        {
            fs.Add($@"{local}\CrashDumps\blender.exe.{9000 + i}.dmp", (long)(0.52 * GB), Ago(10 + (i * 9)));
        }

        // Outlook, VMs and app bundles.
        fs.Add(local + @"\Microsoft\Outlook\conta-principal.ost", 11 * GB, Ago(0.05));
        fs.Add(local + @"\Docker\wsl\disk\docker_data.vhdx", 64 * GB, Ago(0.5));
        fs.Add(local + @"\Packages\CanonicalGroupLimited.Ubuntu\LocalState\ext4.vhdx", 38 * GB, Ago(2));
        fs.Spread(u + @"\AppData\Roaming\Claude\vm_bundles", 9 * GB, 3, "img", Ago(14));

        // Personal data.
        fs.Spread(u + @"\Documents", 48 * GB, 120, "docx", Ago(5));
        fs.Spread(u + @"\Pictures", 72 * GB, 200, "jpg", Ago(8));
        fs.Spread(u + @"\Videos", 121 * GB, 40, "mp4", Ago(30));
        fs.Spread(u + @"\Projects\vision", 22 * GB, 60, "bin", Ago(1));
        fs.Spread(u + @"\Projects\blender-mcp", 9 * GB, 30, "py", Ago(0.5));
        fs.Spread(u + @"\Projects\site", 6 * GB, 40, "js", Ago(12));
        fs.Add(u + @"\Downloads\Blender-4.3-windows-x64.msi", (long)(0.4 * GB), Ago(200));
        fs.Add(u + @"\Downloads\dataset-coco-2017.7z", 19 * GB, Ago(150));
        fs.Spread(u + @"\Downloads\dataset-coco-2017", 19 * GB, 6, "jpg", Ago(150));
        fs.Add(u + @"\Downloads\VMware-workstation.exe", (long)(0.6 * GB), Ago(320));
        fs.Add(u + @"\Videos\ferias-acores-2025.mp4", (long)(3.2 * GB), Ago(160));
        fs.Add(u + @"\Downloads\ferias-acores-2025 (1).mp4", (long)(3.2 * GB), Ago(90));
        fs.Add(u + @"\Desktop\ferias-acores-2025.mp4", (long)(3.2 * GB), Ago(60));
        fs.Add(u + @"\Documents\IRS-2025.pdf", 4 * MB, Ago(200));
        fs.Add(u + @"\Downloads\IRS-2025 (1).pdf", 4 * MB, Ago(199));
        fs.Add(u + @"\Downloads\fatura-novembro.pdf", 2 * MB, Ago(4));
        fs.Add(u + @"\Downloads\SDXL-lora-pack.rar", (long)(3.5 * GB), Ago(40));
        fs.AddCloudOnly(u + @"\OneDrive\Arquivo\backup-2022.zip", 25 * GB);
        fs.Spread(u + @"\OneDrive\Trabalho", 6 * GB, 60, "pdf", Ago(3));

        // Another, stale profile.
        fs.Add(@"C:\Users\antigo\NTUSER.DAT", 8 * MB, Ago(420));
        fs.Spread(@"C:\Users\antigo\Documents", 14 * GB, 50, "docx", Ago(420));
    }

    /// <summary>Synthesizes 8 weekly snapshots with the disk filling up, so the growth view is meaningful.</summary>
    private static void SeedHistory(Backend backend, InMemoryFileSystem fs, DateTime now)
    {
        var scan = new Scanner(fs, fs, backend.Time).ScanAsync(@"C:\", new ScanOptions(), null, CancellationToken.None).GetAwaiter().GetResult();
        var current = SnapshotBuilder.FromScan(scan, [], DiskDoctorService.AppVersion, backend.Rules.RulesVersion);
        var u = @"C:\Users\paulo";
        var growth = new (string Path, long PerWeek)[]
        {
            (u + @"\AppData\Local\uv\cache\wheels-v5", 900 * MB),
            (u + @"\AppData\Local\uv\cache\archive-v0", 400 * MB),
            (u + @"\.cache\huggingface\hub\models--meta-llama--Llama-3.1-8B", 2 * GB),
            (u + @"\AppData\Local\Docker\wsl\disk", (long)(1.3 * GB)),
            (u + @"\Downloads", 700 * MB),
            (u + @"\AppData\Local\Temp\nvidia-driver-566", 450 * MB),
            (u + @"\Pictures", 600 * MB),
            (u + @"\Projects\vision", 500 * MB),
        };

        var used = fs.TotalBytes;
        for (var week = 7; week >= 1; week--)
        {
            var folders = current.Folders.Select(f =>
            {
                var delta = growth.Where(g => WinPath.IsSameOrUnder(g.Path, f.Path)).Sum(g => g.PerWeek * week);
                return f with { ApparentBytes = Math.Max(0, f.ApparentBytes - delta), ReclaimableBytes = Math.Max(0, f.ReclaimableBytes - delta) };
            }).ToList();
            var at = now.AddDays(-7 * week);
            var weekUsed = used - growth.Sum(g => g.PerWeek * week) + (2 * GB);
            var header = current.Header with { StartedUtc = at.AddMinutes(-3), FinishedUtc = at };
            var large = current.LargeFiles.Where(f => !f.Path.Contains("Llama", StringComparison.Ordinal) || week < 3).ToList();
            backend.Store.Save(new SnapshotData(header, folders, large, [new DriveSample(at, @"C:\", DiskTotal, DiskTotal - weekUsed - (95L * GB))]));
        }

        backend.Store.Save(current with { Drives = [new DriveSample(now, @"C:\", DiskTotal, fs.FreeBytes(DiskTotal))] });
    }

    /// <summary>Directory tree in memory with hardlink and cloud-only support.</summary>
    public sealed class InMemoryFileSystem : IDirectoryReader, IFileIdentityProvider
    {
        private readonly Dictionary<string, Node> _nodes = new(StringComparer.OrdinalIgnoreCase);
        private readonly Lock _gate = new();
        private ulong _nextId = 1;

        public InMemoryFileSystem() => _nodes[@"C:\"] = new Node(@"C:\", true, 0, DateTime.UtcNow, 0, 1, false);

        public long TotalBytes
        {
            get
            {
                lock (_gate)
                {
                    return _nodes.Values.Where(n => !n.IsDirectory && !n.CloudOnly).Sum(n => n.Size);
                }
            }
        }

        public long FreeBytes(long total) => total - TotalBytes - (95L * GB); // 95 GB unaccounted (restore points, metadata)

        public void Add(string path, long size, DateTime modified, uint links = 1)
        {
            lock (_gate)
            {
                EnsureParent(path, modified);
                _nodes[path] = new Node(path, false, size, modified, _nextId++, links, false);
            }
        }

        public void AddCloudOnly(string path, long size)
        {
            lock (_gate)
            {
                EnsureParent(path, DateTime.UtcNow);
                _nodes[path] = new Node(path, false, size, DateTime.UtcNow.AddDays(-400), _nextId++, 1, true);
            }
        }

        /// <summary>Spreads a total size over a number of files with a realistic size distribution.</summary>
        public void Spread(string directory, long total, int count, string extension, DateTime modified, double hardlinkedShare = 0)
        {
            var weights = Enumerable.Range(1, count).Select(i => 1.0 / Math.Pow(i, 0.8)).ToArray();
            var sum = weights.Sum();
            var hardlinkedFiles = (int)Math.Round(count * hardlinkedShare);
            for (var i = 0; i < count; i++)
            {
                var size = (long)(total * weights[i] / sum);
                Add(WinPath.Combine(directory, $"{extension}-{i:D3}.{extension}"), size, modified.AddHours(-i * 7), i % 2 == 0 && i / 2 < hardlinkedFiles ? 2u : 1u);
            }
        }

        public void Remove(string path)
        {
            lock (_gate)
            {
                foreach (var key in _nodes.Keys.Where(k => WinPath.IsSameOrUnder(k, path)).ToList())
                {
                    _nodes.Remove(key);
                }
            }
        }

        public void ClearContents(string directory)
        {
            lock (_gate)
            {
                foreach (var key in _nodes.Keys.Where(k => WinPath.IsSameOrUnder(k, directory) && !WinPath.AreSame(k, directory)).ToList())
                {
                    _nodes.Remove(key);
                }
            }
        }

        public IEnumerable<FsEntry> Enumerate(string directoryPath)
        {
            var p = WinPath.Normalize(directoryPath) ?? directoryPath;
            lock (_gate)
            {
                if (!_nodes.TryGetValue(p, out var dir) || !dir.IsDirectory)
                {
                    throw new DirectoryReadException(p, DirectoryReadError.NotFound, 3);
                }

                return _nodes.Values.Where(n => WinPath.GetParent(n.Path) is { } parent && WinPath.AreSame(parent, p)).Select(n => n.ToEntry()).ToList();
            }
        }

        public FsEntry? GetEntry(string path)
        {
            var p = WinPath.Normalize(path) ?? path;
            lock (_gate)
            {
                return _nodes.TryGetValue(p, out var n) ? n.ToEntry() : null;
            }
        }

        public FileIdentity? TryGet(string filePath)
        {
            lock (_gate)
            {
                return _nodes.TryGetValue(filePath, out var n) ? new FileIdentity(n.Links, 7, n.Id) : null;
            }
        }

        public bool Exists(string path)
        {
            lock (_gate)
            {
                return _nodes.ContainsKey(path);
            }
        }

        private void EnsureParent(string path, DateTime modified)
        {
            var parent = WinPath.GetParent(path);
            while (parent is not null && !_nodes.ContainsKey(parent))
            {
                _nodes[parent] = new Node(parent, true, 0, modified, _nextId++, 1, false);
                parent = WinPath.GetParent(parent);
            }
        }

        private sealed record Node(string Path, bool IsDirectory, long Size, DateTime Modified, ulong Id, uint Links, bool CloudOnly)
        {
            public FsEntry ToEntry()
            {
                var attributes = IsDirectory ? FileAttributeBits.Directory : 0u;
                if (CloudOnly)
                {
                    attributes |= FileAttributeBits.RecallOnDataAccess | FileAttributeBits.ReparsePoint;
                }

                return new FsEntry(WinPath.IsRoot(Path) ? Path : WinPath.GetName(Path), attributes, Size, Modified, CloudOnly ? ReparseTags.CloudFiles : 0);
            }
        }
    }

    private sealed class DemoEnvironment : ISystemEnvironment
    {
        private static readonly Dictionary<string, string> Vars = new(StringComparer.OrdinalIgnoreCase)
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
            ["OneDrive"] = @"C:\Users\paulo\OneDrive",
        };

        public IReadOnlyList<string> FixedDriveRoots => [@"C:\", @"D:\"];

        public string? GetVariable(string name) => Vars.TryGetValue(name, out var v) ? v : null;
    }

    /// <summary>Simulated content: same size and same name (ignoring a " (n)" copy suffix) means same content.</summary>
    private sealed class DemoHasher : DiskDoctor.Domain.Duplicates.IFileHasher
    {
        public string? Hash(string path, DiskDoctor.Domain.Duplicates.HashScope scope, CancellationToken cancellationToken)
        {
            var fileName = Path.GetFileName(path);
            if (System.Text.RegularExpressions.Regex.IsMatch(fileName, @"^[a-z0-9]+-\d{3}\."))
            {
                return path.ToUpperInvariant(); // generated filler files: always unique content
            }

            return System.Text.RegularExpressions.Regex.Replace(fileName, @" \(\d+\)(?=\.[^.]+$)", string.Empty).ToUpperInvariant();
        }
    }

    /// <summary>Lists an archive as exactly the content of its sibling folder, i.e. an archive that was extracted.</summary>
    private sealed class DemoArchives(InMemoryFileSystem fs) : DiskDoctor.Domain.Suggestions.IArchiveLister
    {
        public bool Supports(string fileName) =>
            fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase);

        public IReadOnlyList<DiskDoctor.Domain.Suggestions.ArchiveEntry>? List(string archivePath, CancellationToken cancellationToken)
        {
            var folder = archivePath[..archivePath.LastIndexOf('.')];
            if (fs.GetEntry(folder) is not { IsDirectory: true })
            {
                return null;
            }

            var entries = new List<DiskDoctor.Domain.Suggestions.ArchiveEntry>();
            void Walk(string dir, string relative)
            {
                foreach (var e in fs.Enumerate(dir))
                {
                    var rel = relative.Length == 0 ? e.Name : relative + "\\" + e.Name;
                    entries.Add(new(rel, e.Length, e.IsDirectory));
                    if (e.IsDirectory)
                    {
                        Walk(dir + "\\" + e.Name, rel);
                    }
                }
            }

            Walk(folder, string.Empty);
            return entries;
        }
    }

    /// <summary>Canned vssadmin/DISM output (English Windows), as the elevated helper would return it.</summary>
    private sealed class DemoSystemProbe : DiskDoctor.Domain.SystemItems.ISystemProbe
    {
        public async Task<DiskDoctor.Domain.SystemItems.SystemProbeResult> RunAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(300, cancellationToken).ConfigureAwait(true);
            const string Vss = "vssadmin 1.1 - Volume Shadow Copy Service administrative command-line tool\n(C) Copyright 2001-2013 Microsoft Corp.\n\n"
                + "Shadow Copy Storage association\n   For volume: (C:)\\\\?\\Volume{6d1f8a2c}\\\n   Shadow Copy Storage volume: (C:)\\\\?\\Volume{6d1f8a2c}\\\n"
                + "   Used Shadow Copy Storage space: 9.84 GB (3%)\n   Allocated Shadow Copy Storage space: 10.2 GB (3%)\n   Maximum Shadow Copy Storage space: 29.8 GB (10%)\n";
            const string Dism = "Deployment Image Servicing and Management tool\nVersion: 10.0.26100.1\n\nComponent Store (WinSxS) information:\n\n"
                + "Windows Explorer Reported Size of Component Store : 11.0 GB\n\nActual Size of Component Store : 10.6 GB\n\n"
                + "    Shared with Windows : 6.12 GB\n    Backups and Disabled Features : 3.91 GB\n    Cache and Temporary Data :  612.40 MB\n\n"
                + "Date of Last Cleanup : 2026-06-02 09:14:55\n\nNumber of Reclaimable Packages : 4\nComponent Store Cleanup Recommended : Yes\n\nThe operation completed successfully.\n";
            return new(DiskDoctor.Domain.SystemItems.ProbeStatus.Completed,
            [
                new(DiskDoctor.Domain.SystemItems.ProbeCommand.ShadowStorageId, 0, Vss, string.Empty, false),
                new(DiskDoctor.Domain.SystemItems.ProbeCommand.ComponentStoreId, 0, Dism, string.Empty, false),
            ]);
        }
    }

    private sealed class DemoDrives(InMemoryFileSystem fs) : IDriveProvider, IFreeSpaceProbe
    {
        public IReadOnlyList<DriveStatus> GetDrives() =>
        [
            new(@"C:\", "Windows", "NTFS", DriveKind.Fixed, true, DiskTotal, fs.FreeBytes(DiskTotal)),
            new(@"D:\", "Dados", "NTFS", DriveKind.Fixed, true, 1863L * GB, 911L * GB),
            new(@"E:\", "MSFS2024", "NTFS", DriveKind.Fixed, true, 932L * GB, 606L * GB),
            new(@"F:\", "Community", "NTFS", DriveKind.Fixed, true, 466L * GB, 227L * GB),
            new(@"H:\", "Backup Fotos", "NTFS", DriveKind.Fixed, true, 931L * GB, 753L * GB),
            new(@"I:\", "Projetos", "NTFS", DriveKind.Fixed, true, 74L * GB, (long)(7.3 * GB)),
            new(@"K:\", "Backup Sistema", "NTFS", DriveKind.Removable, true, 931L * GB, 575L * GB),
            new(@"Z:\", string.Empty, string.Empty, DriveKind.Optical, false, 0, 0),
        ];

        public long? GetFreeBytes(string path) => path.StartsWith('C') || path.StartsWith('c') ? fs.FreeBytes(DiskTotal) : 911L * GB;
    }

    private sealed class DemoCommands(InMemoryFileSystem fs) : ICommandRunner
    {
        public string? ResolveExecutable(string executable) => executable switch
        {
            "uv" => @"C:\Users\paulo\.local\bin\uv.exe",
            "pip" => @"C:\Users\paulo\AppData\Local\Programs\Python\Python312\Scripts\pip.exe",
            "dotnet" => @"C:\Program Files\dotnet\dotnet.exe",
            _ => null, // npm not installed in the demo: shows the "tool missing" path
        };

        public async Task<CommandResult> RunAsync(string resolvedExecutable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
        {
            await Task.Delay(400, cancellationToken).ConfigureAwait(false);
            var tool = Path.GetFileNameWithoutExtension(resolvedExecutable);
            var args = string.Join(' ', arguments);
            var local = @"C:\Users\paulo\AppData\Local";
            switch (tool, args)
            {
                case ("uv", "cache dir"):
                    return new CommandResult(0, local + @"\uv\cache" + "\n", string.Empty, false);
                case ("pip", "cache dir"):
                    return new CommandResult(0, local + @"\pip\Cache" + "\n", string.Empty, false);
                case ("uv", "cache clean"):
                    fs.ClearContents(local + @"\uv\cache");
                    return new CommandResult(0, "Removed 4,812 files (24.0GiB)\n", string.Empty, false);
                case ("pip", "cache purge"):
                    fs.ClearContents(local + @"\pip\Cache");
                    return new CommandResult(0, "Files removed: 45\n", string.Empty, false);
                case ("dotnet", "nuget locals all --clear"):
                    fs.ClearContents(@"C:\Users\paulo\.nuget\packages");
                    return new CommandResult(0, "Clearing NuGet global packages folder\nLocal resources cleared.\n", string.Empty, false);
                default:
                    return new CommandResult(1, string.Empty, "unknown demo command", false);
            }
        }
    }

    /// <summary>Simulates "uvx blender-mcp" holding the uv cache until the user terminates it.</summary>
    private sealed class DemoLocks : ILockDetector
    {
        private readonly HashSet<int> _terminated = [];

        public Task<IReadOnlyList<LockingProcess>> FindLockersAsync(LockQuery query, CancellationToken cancellationToken)
        {
            IReadOnlyList<LockingProcess> lockers = [];
            if (query.TargetPaths.Any(p => p.Contains(@"\uv\cache", StringComparison.OrdinalIgnoreCase)))
            {
                lockers = new[]
                {
                    new LockingProcess(18244, "uvx.exe", @"C:\Users\paulo\.local\bin\uvx.exe", "uvx blender-mcp", 4120, "claude.exe", LockReason.ToolProcess),
                    new LockingProcess(18260, "python.exe", @"C:\Users\paulo\AppData\Local\uv\cache\archive-v0\Hq3x\Scripts\python.exe", @"C:\Users\paulo\AppData\Local\uv\cache\archive-v0\Hq3x\Scripts\python.exe -m blender_mcp.server", 18244, "uvx.exe", LockReason.OpenFile),
                    new LockingProcess(9120, "uv.exe", @"C:\Users\paulo\.local\bin\uv.exe", "uv run train.py --epochs 40", 7740, "pwsh.exe", LockReason.ToolProcess),
                }.Where(l => !_terminated.Contains(l.ProcessId)).ToList();
            }

            return Task.FromResult(lockers);
        }

        public OperationOutcome Terminate(int processId)
        {
            _terminated.Add(processId);
            return OperationOutcome.Ok;
        }
    }

    private sealed class DemoRecycler(InMemoryFileSystem fs) : IRecycler
    {
        public OperationOutcome MoveToRecycleBin(string path)
        {
            fs.Remove(path);
            return OperationOutcome.Ok;
        }

        public OperationOutcome DeletePermanently(string path)
        {
            fs.Remove(path);
            return OperationOutcome.Ok;
        }
    }

    private sealed class DemoCanonicalizer(InMemoryFileSystem fs) : IPathCanonicalizer
    {
        public string? Canonicalize(string path) => WinPath.Normalize(path) is { } p && fs.Exists(p) ? p : null;
    }

    private sealed class DemoScheduler : IScanScheduler
    {
        public bool IsEnabled { get; private set; } = true;

        public string? Enable(string root, DayOfWeek day, TimeOnly time)
        {
            IsEnabled = true;
            return null;
        }

        public string? Disable()
        {
            IsEnabled = false;
            return null;
        }
    }

    private sealed class InMemoryActionLog : IActionLog
    {
        private readonly List<ActionLogEntry> _entries = [];

        public void Append(ActionLogEntry entry)
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        }
    }

    private sealed class InMemorySnapshotStore : ISnapshotStore
    {
        private readonly List<SnapshotData> _snapshots = [];
        private readonly List<DriveSample> _samples = [];

        public long Save(SnapshotData snapshot)
        {
            var id = _snapshots.Count + 1;
            _snapshots.Add(snapshot with { Header = snapshot.Header with { Id = id } });
            _samples.AddRange(snapshot.Drives);
            return id;
        }

        public IReadOnlyList<SnapshotHeader> ListSnapshots(string? root = null) =>
            _snapshots.Select(s => s.Header).Where(h => root is null || WinPath.AreSame(h.Root, root)).OrderBy(h => h.FinishedUtc).ToList();

        public IReadOnlyList<FolderSize> LoadFolders(long snapshotId) => _snapshots[(int)snapshotId - 1].Folders;

        public IReadOnlyList<LargeFileRecord> LoadLargeFiles(long snapshotId) => _snapshots[(int)snapshotId - 1].LargeFiles;

        public void SaveDriveSamples(IReadOnlyList<DriveSample> samples, long? snapshotId = null) => _samples.AddRange(samples);

        public IReadOnlyList<DriveSample> LoadDriveSamples(string? drive = null) =>
            _samples.Where(s => drive is null || WinPath.AreSame(s.Drive, drive)).OrderBy(s => s.CapturedUtc).ToList();
    }
}
