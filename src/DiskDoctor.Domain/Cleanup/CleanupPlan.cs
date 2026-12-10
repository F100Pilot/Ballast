using DiskDoctor.Domain.Rules;

namespace DiskDoctor.Domain.Cleanup;

public sealed record CleanupItem(
    string Path,
    bool IsDirectory,
    long ApparentBytes,
    long ReclaimableBytes,
    DateTime LastWriteUtc,
    bool IsRecent,
    bool SelectedByDefault,
    bool IsLarge);

public sealed record ExcludedItem(string Path, string Reason);

public enum PlanWarningKind
{
    SharedByHardlinks,
    RecentItems,
    ToolMissing,
    MayRequireAdmin,
    LargeItems,
    NothingFound,
    LocateFailed,
    WholeCacheCommand,
    TooNewExcluded,
}

public sealed record PlanWarning(PlanWarningKind Kind, string Message);

/// <summary>Dry-run result for one category: the exact items, method and totals.</summary>
public sealed record CategoryPlan(
    Rule Rule,
    CleanupMethod Method,
    CommandSpec? Command,
    string? ResolvedExecutable,
    IReadOnlyList<string> Locations,
    IReadOnlyList<CleanupItem> Items,
    IReadOnlyList<ExcludedItem> Excluded,
    IReadOnlyList<PlanWarning> Warnings)
{
    public long TotalApparentBytes => Items.Sum(i => i.ApparentBytes);

    public long TotalReclaimableBytes => Items.Sum(i => i.ReclaimableBytes);

    public bool IsActionable => Rule.IsActionable && Method != CleanupMethod.None && Items.Count > 0;

    public bool HasWarning(PlanWarningKind kind) => Warnings.Any(w => w.Kind == kind);
}
