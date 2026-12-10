using System.Diagnostics;
using System.Management;

using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.FileSystem;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.RestartManager;

using DomainPath = DiskDoctor.Domain.Common.WinPath;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>
/// Two-layer lock detection (ADR-0004): Restart Manager over a bounded set of relevant files, plus
/// matching of running processes (executable inside target, command line referencing target, owning tool).
/// </summary>
public sealed class Win32LockDetector : ILockDetector
{
    public const int MaxRegisteredFiles = 5000;
    public const int MaxVisitedEntries = 200_000;
    private const int RegisterBatch = 500;
    private static readonly TimeSpan RecentWindow = TimeSpan.FromMinutes(10);
    private static readonly string[] ModuleExtensions = [".exe", ".dll", ".pyd", ".node", ".lock"];

    private static readonly Dictionary<string, string[]> ToolProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["uv"] = ["uv.exe", "uvx.exe", "uvw.exe"],
        ["pip"] = ["pip.exe", "pip3.exe"],
    };

    private readonly IDirectoryReader _reader;

    public Win32LockDetector(IDirectoryReader reader) => _reader = reader ?? throw new ArgumentNullException(nameof(reader));

    public Task<IReadOnlyList<LockingProcess>> FindLockersAsync(LockQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Task.Run<IReadOnlyList<LockingProcess>>(() => Find(query, cancellationToken), cancellationToken);
    }

    public OperationOutcome Terminate(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            process.Kill(entireProcessTree: false);
            return process.WaitForExit(5000) ? OperationOutcome.Ok : new OperationOutcome(false, 0, "O processo não terminou em 5 s.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return new OperationOutcome(false, ex.HResult, ex.Message);
        }
    }

    private List<LockingProcess> Find(LockQuery query, CancellationToken ct)
    {
        var processes = ProcessSnapshot.Take();
        var self = Environment.ProcessId;
        var found = new Dictionary<int, LockingProcess>();

        void Add(int pid, LockReason reason)
        {
            if (pid == self || found.ContainsKey(pid))
            {
                return;
            }

            processes.TryGetValue(pid, out var p);
            var parent = p?.ParentId is { } ppid && processes.TryGetValue(ppid, out var pp) ? pp : null;
            found[pid] = new LockingProcess(pid, p?.Name ?? $"PID {pid}", p?.ExecutablePath, p?.CommandLine, p?.ParentId, parent?.Name, reason);
        }

        foreach (var pid in RestartManagerQuery(CollectFiles(query.TargetPaths, ct)))
        {
            Add(pid, LockReason.OpenFile);
        }

        var targets = query.TargetPaths.Select(DomainPath.Normalize).OfType<string>().ToList();
        var toolNames = query.ToolExecutableNames
            .SelectMany(t => ToolProcesses.TryGetValue(t, out var names) ? names : [])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in processes.Values)
        {
            if (p.ExecutablePath is { } exe && DomainPath.Normalize(exe) is { } exeNorm && targets.Any(t => DomainPath.IsSameOrUnder(exeNorm, t)))
            {
                Add(p.Id, LockReason.ExecutableInside);
            }
            else if (p.CommandLine is { } cmd && targets.Any(t => cmd.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                Add(p.Id, LockReason.CommandLineReference);
            }
            else if (toolNames.Contains(p.Name))
            {
                Add(p.Id, LockReason.ToolProcess);
            }
        }

        return found.Values.OrderBy(l => l.ProcessId).ToList();
    }

    /// <summary>Bounded set of files most likely to be held open: modules, lock files and recently written files.</summary>
    private List<string> CollectFiles(IReadOnlyList<string> targets, CancellationToken ct)
    {
        var files = new List<string>();
        var recent = DateTime.UtcNow - RecentWindow;
        var stack = new Stack<string>();
        foreach (var target in targets)
        {
            var entry = _reader.GetEntry(target);
            if (entry is null || entry.IsLink)
            {
                continue;
            }

            if (!entry.IsDirectory)
            {
                files.Add(target);
            }
            else
            {
                stack.Push(target);
            }
        }

        var visited = 0;
        while (stack.Count > 0 && files.Count < MaxRegisteredFiles && visited < MaxVisitedEntries)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            IEnumerable<FsEntry> children;
            try
            {
                children = _reader.Enumerate(dir);
            }
            catch (DirectoryReadException)
            {
                continue;
            }

            foreach (var child in children)
            {
                visited++;
                if (child.IsLink || child.IsCloudOnly)
                {
                    continue;
                }

                var path = DomainPath.Combine(dir, child.Name);
                if (child.IsDirectory)
                {
                    stack.Push(path);
                }
                else if (ModuleExtensions.Any(e => child.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) || child.LastWriteUtc >= recent)
                {
                    files.Add(path);
                    if (files.Count >= MaxRegisteredFiles)
                    {
                        break;
                    }
                }
            }
        }

        return files;
    }

    private static unsafe List<int> RestartManagerQuery(List<string> files)
    {
        var pids = new List<int>();
        if (files.Count == 0)
        {
            return pids;
        }

        Span<char> key = stackalloc char[(int)PInvoke.CCH_RM_SESSION_KEY + 1];
        if (PInvoke.RmStartSession(out var session, key) != WIN32_ERROR.ERROR_SUCCESS)
        {
            return pids;
        }

        try
        {
            foreach (var batch in files.Chunk(RegisterBatch))
            {
                if (PInvoke.RmRegisterResources(session, batch, [], []) != WIN32_ERROR.ERROR_SUCCESS)
                {
                    return pids;
                }
            }

            uint count = 0;
            var status = PInvoke.RmGetList(session, out var needed, ref count, [], out _);
            if (status == WIN32_ERROR.ERROR_MORE_DATA && needed > 0)
            {
                var infos = new RM_PROCESS_INFO[needed + 4];
                count = (uint)infos.Length;
                status = PInvoke.RmGetList(session, out _, ref count, infos, out _);
                if (status == WIN32_ERROR.ERROR_SUCCESS)
                {
                    for (var i = 0; i < count; i++)
                    {
                        pids.Add((int)infos[i].Process.dwProcessId);
                    }
                }
            }
        }
        finally
        {
            _ = PInvoke.RmEndSession(session);
        }

        return pids;
    }

    private sealed record ProcessInfo(int Id, string Name, string? ExecutablePath, string? CommandLine, int? ParentId);

    private static class ProcessSnapshot
    {
        /// <summary>WMI Win32_Process; CommandLine is null for elevated/other-user processes when not admin.</summary>
        public static Dictionary<int, ProcessInfo> Take()
        {
            var map = new Dictionary<int, ProcessInfo>();
            using var searcher = new ManagementObjectSearcher("SELECT ProcessId, Name, ExecutablePath, CommandLine, ParentProcessId FROM Win32_Process");
            using var results = searcher.Get();
            foreach (var item in results)
            {
                using (item)
                {
                    var id = Convert.ToInt32(item["ProcessId"], System.Globalization.CultureInfo.InvariantCulture);
                    var parent = item["ParentProcessId"] is { } pp ? Convert.ToInt32(pp, System.Globalization.CultureInfo.InvariantCulture) : (int?)null;
                    map[id] = new ProcessInfo(id, item["Name"] as string ?? string.Empty, item["ExecutablePath"] as string, item["CommandLine"] as string, parent);
                }
            }

            return map;
        }
    }
}
