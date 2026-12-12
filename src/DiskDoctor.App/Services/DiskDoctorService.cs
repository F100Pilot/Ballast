using System.IO;
using System.Reflection;

using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Reporting;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Safety;
using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Snapshots;
using DiskDoctor.Domain.Suggestions;
using DiskDoctor.Domain.Visualization;

namespace DiskDoctor.App.Services;

/// <summary>Application facade: the only entry point view models use to reach the domain.</summary>
public sealed class DiskDoctorService
{
    private readonly Backend _backend;
    private readonly CleanupPlanner _planner;
    private readonly CleanupExecutor _executor;
    private readonly SuggestionEngine _suggestions;
    private readonly ExtractedArchiveDetector? _archives;

    public DiskDoctorService(Backend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        Matcher = new RuleMatcher(backend.Rules, backend.Environment);
        DenyList = DenyList.CreateDefault(backend.Environment, backend.DataDirectory);
        _planner = new CleanupPlanner(backend.Reader, backend.Identity, backend.Commands, DenyList, backend.Environment, backend.Time);
        _executor = new CleanupExecutor(DenyList, backend.Canonicalizer, backend.Reader, backend.Locks, backend.Recycler, backend.Commands, backend.FreeSpace, backend.Log, backend.Time);
        _suggestions = new SuggestionEngine(backend.Rules, Matcher, backend.Time);
        _archives = backend.Archives is null ? null : new ExtractedArchiveDetector(backend.Archives, backend.Reader);
        Duplicates = backend.Hasher is null ? null : new DiskDoctor.Domain.Duplicates.DuplicateFinder(backend.Reader, backend.Identity, backend.Hasher);
    }

    public static string AppVersion { get; } =
        typeof(DiskDoctorService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public RuleSet Rules => _backend.Rules;

    public RuleMatcher Matcher { get; }

    public DenyList DenyList { get; }

    public ISystemEnvironment Environment => _backend.Environment;

    public TimeProvider Time => _backend.Time;

    public bool IsDemo => _backend.IsDemo;

    public string DataDirectory => _backend.DataDirectory;

    public string LogDirectory => _backend.LogDirectory;

    public string ReportsDirectory => _backend.ReportsDirectory;

    public IReadOnlyList<string> RuleWarnings => _backend.RuleWarnings;

    public IScanScheduler Scheduler => _backend.Scheduler;

    /// <summary>Duplicate finder; null when this backend cannot read file contents.</summary>
    public DiskDoctor.Domain.Duplicates.DuplicateFinder? Duplicates { get; }

    /// <summary>True when the path still exists (file or folder).</summary>
    public bool Exists(string path) => _backend.Reader.GetEntry(path) is not null;

    /// <summary>US-8.1 elevated measurement; null when this build cannot start the helper.</summary>
    public DiskDoctor.Domain.SystemItems.ISystemProbe? SystemProbe => _backend.SystemProbe;

    public IReadOnlyList<DriveStatus> GetDrives() => _backend.Drives.GetDrives();

    /// <summary>The ready drive that contains the path, or null (used to show "% do disco").</summary>
    public DriveStatus? DriveOf(string path)
    {
        var normalized = WinPath.Normalize(path);
        return normalized is null
            ? null
            : GetDrives().Where(d => d.IsReady && d.TotalBytes > 0 && WinPath.Normalize(d.Root) is { } root && WinPath.IsSameOrUnder(normalized, root))
                .OrderByDescending(d => d.Root.Length)
                .FirstOrDefault();
    }

    public Task<ScanResult> ScanAsync(string root, ScanProgress progress, CancellationToken cancellationToken) =>
        new Scanner(_backend.Reader, _backend.Identity, _backend.Time).ScanAsync(root, new ScanOptions(), progress, cancellationToken);

    /// <summary>Rule-based suggestions plus already-extracted archives (US-5.3), which need to read archive listings.</summary>
    public IReadOnlyList<Suggestion> Suggest(ScanResult scan)
    {
        var suggestions = _suggestions.Build(scan);
        return _archives is not null && ExtractedArchiveDetector.ToSuggestion(_archives.Find(scan)) is { } archives
            ? [.. suggestions, archives]
            : suggestions;
    }

    /// <summary>Measures a finished scan and appends it to perf.jsonl (real scans only; the demo is not a measurement).</summary>
    public ScanMetrics RecordMetrics(ScanResult result, ScanProgress progress, TimeSpan elapsed)
    {
        var metrics = ScanMetrics.From(result, progress, elapsed, new ScanOptions().DegreeOfParallelism);
        if (!IsDemo)
        {
            PerfLog.Append(LogDirectory, metrics, AppVersion);
        }

        return metrics;
    }

    public IReadOnlyList<UsageSlice> Breakdown(ScanResult scan, DriveStatus drive) =>
        UsageBreakdown.Compute(scan, Matcher, _backend.Environment, drive.TotalBytes, drive.FreeBytes);

    public long SaveSnapshot(ScanResult scan)
    {
        var now = _backend.Time.GetUtcNow().UtcDateTime;
        var samples = GetDrives().Where(d => d.IsReady && d.Kind == DriveKind.Fixed)
            .Select(d => new DriveSample(now, d.Root, d.TotalBytes, d.FreeBytes)).ToList();
        return _backend.Store.Save(SnapshotBuilder.FromScan(scan, samples, AppVersion, _backend.Rules.RulesVersion));
    }

    public IReadOnlyList<SnapshotHeader> ListSnapshots(string? root = null) => _backend.Store.ListSnapshots(root);

    public SnapshotComparison Compare(SnapshotHeader older, SnapshotHeader newer)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);
        return SnapshotDiff.Compare(
            _backend.Store.LoadFolders(older.Id), _backend.Store.LoadFolders(newer.Id),
            _backend.Store.LoadLargeFiles(older.Id), _backend.Store.LoadLargeFiles(newer.Id));
    }

    public IReadOnlyList<DriveSample> FreeSpaceHistory(string drive) => _backend.Store.LoadDriveSamples(drive);

    public Task<CategoryPlan> PlanAsync(Rule rule, CancellationToken cancellationToken) => _planner.PlanAsync(rule, cancellationToken);

    public Task<CategoryExecutionResult> ExecuteAsync(CategoryPlan plan, IReadOnlyCollection<string> selected, DeletionMode mode, CancellationToken cancellationToken) =>
        _executor.ExecuteAsync(plan, selected, mode, cancellationToken);

    public OperationOutcome TerminateProcess(int processId) => _backend.Locks.Terminate(processId);

    public (string Html, string Text) ExportReport(ScanResult? scan, SnapshotComparison? comparison, IReadOnlyList<Suggestion> suggestions)
    {
        var now = _backend.Time.GetUtcNow().UtcDateTime;
        var drives = GetDrives().Where(d => d.IsReady).Select(d => new DriveSample(now, d.Root, d.TotalBytes, d.FreeBytes)).ToList();
        SnapshotHeader? header = null;
        IReadOnlyList<FolderSize> top = [];
        IReadOnlyList<LargeFileRecord> large = [];
        if (scan is { IsComplete: true })
        {
            var data = SnapshotBuilder.FromScan(scan, drives, AppVersion, _backend.Rules.RulesVersion, maxDepth: 3);
            header = data.Header;
            top = data.Folders.Where(f => f.Depth is >= 1 and <= 3).OrderByDescending(f => f.ApparentBytes).Take(25).ToList();
            large = data.LargeFiles.Where(f => f.SizeBytes >= 1L << 30).Take(50).ToList();
        }

        var input = new ReportInput(now, AppVersion, drives, header, top, large, comparison, suggestions);
        Directory.CreateDirectory(_backend.ReportsDirectory);
        var stamp = now.ToLocalTime().ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
        var html = Path.Combine(_backend.ReportsDirectory, $"DiskDoctor-{stamp}.html");
        var text = Path.Combine(_backend.ReportsDirectory, $"DiskDoctor-{stamp}.txt");
        File.WriteAllText(html, ReportBuilder.BuildHtml(input));
        File.WriteAllText(text, ReportBuilder.BuildText(input));
        return (html, text);
    }
}
