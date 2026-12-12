using DiskDoctor.Domain.Common;

namespace DiskDoctor.Domain.Scanning;

/// <summary>
/// Throughput of one scan, used to check NFR-2 (500 GB in under 5 minutes) on real hardware.
/// Holds counts and timings only: no file names (NFR-4).
/// </summary>
public sealed record ScanMetrics(string Root, DateTime StartedUtc, TimeSpan Elapsed, long Files, long Directories, long Bytes, int DegreeOfParallelism, bool Completed)
{
    public const long TargetBytes = 500L * 1000 * 1000 * 1000;

    public static readonly TimeSpan TargetTime = TimeSpan.FromMinutes(5);

    public static ScanMetrics From(ScanResult result, ScanProgress progress, TimeSpan elapsed, int degreeOfParallelism)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(progress);
        return new ScanMetrics(result.Root.FullPath, result.StartedUtc, elapsed, progress.FilesScanned, progress.DirectoriesScanned,
            progress.BytesScanned, degreeOfParallelism, result.IsComplete);
    }

    public double FilesPerSecond => Elapsed.TotalSeconds <= 0 ? 0 : Files / Elapsed.TotalSeconds;

    public double BytesPerSecond => Elapsed.TotalSeconds <= 0 ? 0 : Bytes / Elapsed.TotalSeconds;

    /// <summary>
    /// Time this machine would need for 500 GB at the measured rate, or null when the sample is too small to say
    /// (under 1 GB or 1 s). Scan time follows the number of files more than bytes, so this is an indication only.
    /// </summary>
    public TimeSpan? ProjectedForTarget =>
        Bytes < 1_000_000_000 || Elapsed < TimeSpan.FromSeconds(1) ? null : TimeSpan.FromSeconds(Elapsed.TotalSeconds * TargetBytes / Bytes);

    public bool? MeetsTarget => ProjectedForTarget is { } t ? t <= TargetTime : null;

    /// <summary>One line for the status bar, e.g. "1 234 567 ficheiros em 01:23 · 14 873/s · 412 MB/s".</summary>
    public string Summary =>
        $"{ByteFormatter.FormatCount(Files)} ficheiros em {Elapsed:mm\\:ss} · {ByteFormatter.FormatCount((long)FilesPerSecond)}/s · {ByteFormatter.Format((long)BytesPerSecond)}/s"
        + (ProjectedForTarget is { } p ? $" · 500 GB ≈ {(int)p.TotalMinutes} min {p.Seconds:00} s" : string.Empty);
}
