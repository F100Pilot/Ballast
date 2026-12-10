using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Common;

namespace DiskDoctor.Domain.Tests.Support;

internal sealed class FakeCommandRunner : ICommandRunner
{
    public Dictionary<string, string> Executables { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, CommandResult> Results { get; } = new(StringComparer.Ordinal);

    public List<string> Executed { get; } = [];

    public Action? OnRun { get; set; }

    public string? ResolveExecutable(string executable) => Executables.TryGetValue(executable, out var p) ? p : null;

    public Task<CommandResult> RunAsync(string resolvedExecutable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var line = WinPath.GetName(resolvedExecutable) + " " + string.Join(' ', arguments);
        Executed.Add(line);
        OnRun?.Invoke();
        return Task.FromResult(Results.TryGetValue(line, out var r) ? r : new CommandResult(0, string.Empty, string.Empty, false));
    }
}

/// <summary>Identity canonicalization unless overridden (simulates junctions / 8.3 names).</summary>
internal sealed class FakeCanonicalizer(FakeFileSystem fs) : IPathCanonicalizer
{
    public Dictionary<string, string> Overrides { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Canonicalize(string path)
    {
        var n = WinPath.Normalize(path);
        if (n is null)
        {
            return null;
        }

        if (Overrides.TryGetValue(n, out var mapped))
        {
            return mapped;
        }

        return fs.Exists(n) ? n : null;
    }
}

internal sealed class FakeLockDetector : ILockDetector
{
    public List<LockingProcess> Lockers { get; } = [];

    public List<LockQuery> Queries { get; } = [];

    public List<int> Terminated { get; } = [];

    public Task<IReadOnlyList<LockingProcess>> FindLockersAsync(LockQuery query, CancellationToken cancellationToken)
    {
        Queries.Add(query);
        return Task.FromResult<IReadOnlyList<LockingProcess>>(Lockers.ToList());
    }

    public OperationOutcome Terminate(int processId)
    {
        Terminated.Add(processId);
        return OperationOutcome.Ok;
    }
}

internal sealed class FakeRecycler(FakeFileSystem fs) : IRecycler
{
    public List<string> Recycled { get; } = [];

    public List<string> Deleted { get; } = [];

    public HashSet<string> FailOn { get; } = new(StringComparer.OrdinalIgnoreCase);

    public OperationOutcome MoveToRecycleBin(string path) => Act(path, Recycled);

    public OperationOutcome DeletePermanently(string path) => Act(path, Deleted);

    private OperationOutcome Act(string path, List<string> sink)
    {
        if (FailOn.Contains(path))
        {
            return new OperationOutcome(false, 5, "Acesso negado");
        }

        sink.Add(path);
        fs.Remove(path);
        return OperationOutcome.Ok;
    }
}

internal sealed class FakeFreeSpace : IFreeSpaceProbe
{
    public long Free { get; set; } = 1000;

    public long? GetFreeBytes(string path) => Free;
}

internal sealed class InMemoryActionLog : IActionLog
{
    public List<ActionLogEntry> Entries { get; } = [];

    public void Append(ActionLogEntry entry) => Entries.Add(entry);
}
