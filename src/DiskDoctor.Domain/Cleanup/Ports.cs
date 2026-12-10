namespace DiskDoctor.Domain.Cleanup;

public sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut)
{
    public bool Succeeded => !TimedOut && ExitCode == 0;
}

/// <summary>Runs allow-listed commands without a shell (ADR-0002).</summary>
public interface ICommandRunner
{
    /// <summary>Absolute path of an executable found on PATH (honoring PATHEXT), or null.</summary>
    string? ResolveExecutable(string executable);

    Task<CommandResult> RunAsync(string resolvedExecutable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>Resolves junctions, symlinks and 8.3 names to the final path (ADR-0005). Null if the path does not exist.</summary>
public interface IPathCanonicalizer
{
    string? Canonicalize(string path);
}

public enum LockReason
{
    /// <summary>Restart Manager reports an open handle on a file inside the target.</summary>
    OpenFile,

    /// <summary>The process executable lives inside the target.</summary>
    ExecutableInside,

    /// <summary>The process command line references the target.</summary>
    CommandLineReference,

    /// <summary>The process is the tool that owns the target (e.g. uv.exe for the uv cache).</summary>
    ToolProcess,
}

public sealed record LockingProcess(
    int ProcessId,
    string Name,
    string? ExecutablePath,
    string? CommandLine,
    int? ParentProcessId,
    string? ParentName,
    LockReason Reason);

public sealed record LockQuery(IReadOnlyList<string> TargetPaths, IReadOnlyList<string> ToolExecutableNames);

/// <summary>Finds processes using a target (ADR-0004).</summary>
public interface ILockDetector
{
    Task<IReadOnlyList<LockingProcess>> FindLockersAsync(LockQuery query, CancellationToken cancellationToken);

    /// <summary>Terminates one process. Only called after explicit per-process user confirmation.</summary>
    OperationOutcome Terminate(int processId);
}

public sealed record OperationOutcome(bool Succeeded, int ErrorCode = 0, string? Message = null)
{
    public static OperationOutcome Ok { get; } = new(true);
}

/// <summary>Moves items to the Recycle Bin or deletes them (ADR-0005). Never follows reparse points.</summary>
public interface IRecycler
{
    OperationOutcome MoveToRecycleBin(string path);

    OperationOutcome DeletePermanently(string path);
}

public interface IFreeSpaceProbe
{
    long? GetFreeBytes(string path);
}

public enum ActionResult
{
    Recycled,
    Deleted,
    CommandSucceeded,
    CommandFailed,
    Denied,
    Blocked,
    Skipped,
    Error,
    Cancelled,
}

/// <summary>One line of the JSON action log. Never contains file contents (NFR-4).</summary>
public sealed record ActionLogEntry(
    DateTime TimestampUtc,
    Guid ActionId,
    string RuleId,
    string Path,
    string Method,
    long EstimatedBytes,
    long? FreedBytes,
    ActionResult Result,
    int? ErrorCode = null,
    string? Detail = null);

public interface IActionLog
{
    void Append(ActionLogEntry entry);
}
