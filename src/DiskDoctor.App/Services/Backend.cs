using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Snapshots;

namespace DiskDoctor.App.Services;

public interface IScanScheduler
{
    bool IsEnabled { get; }

    string? Enable(string root, DayOfWeek day, TimeOnly time);

    string? Disable();
}

/// <summary>All ports the app needs. Real (Win32) and demo (in-memory) backends provide the same set.</summary>
public sealed record Backend(
    IDirectoryReader Reader,
    IFileIdentityProvider Identity,
    ICommandRunner Commands,
    ILockDetector Locks,
    IRecycler Recycler,
    IFreeSpaceProbe FreeSpace,
    IDriveProvider Drives,
    IPathCanonicalizer Canonicalizer,
    ISnapshotStore Store,
    IActionLog Log,
    ISystemEnvironment Environment,
    TimeProvider Time,
    IScanScheduler Scheduler,
    RuleSet Rules,
    IReadOnlyList<string> RuleWarnings,
    string DataDirectory,
    string LogDirectory,
    string ReportsDirectory,
    bool IsDemo,
    DiskDoctor.Domain.SystemItems.ISystemProbe? SystemProbe = null,
    DiskDoctor.Domain.Suggestions.IArchiveLister? Archives = null,
    DiskDoctor.Domain.Duplicates.IFileHasher? Hasher = null);
