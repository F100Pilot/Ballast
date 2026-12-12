using System.IO;
using System.Text.Json;

using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.App.Services;

/// <summary>
/// Appends one JSON line per scan to <c>perf.jsonl</c> in the log folder, to check NFR-2 on real hardware.
/// Counts and timings only (no file names). Failing to write never affects the scan.
/// </summary>
public static class PerfLog
{
    public const string FileName = "perf.jsonl";

    public static void Append(string logDirectory, ScanMetrics metrics, string appVersion)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        try
        {
            Directory.CreateDirectory(logDirectory);
            var line = JsonSerializer.Serialize(new
            {
                ts = metrics.StartedUtc,
                app = appVersion,
                root = metrics.Root,
                completed = metrics.Completed,
                seconds = Math.Round(metrics.Elapsed.TotalSeconds, 2),
                files = metrics.Files,
                directories = metrics.Directories,
                bytes = metrics.Bytes,
                dop = metrics.DegreeOfParallelism,
                filesPerSecond = Math.Round(metrics.FilesPerSecond),
                bytesPerSecond = Math.Round(metrics.BytesPerSecond),
                projected500GbSeconds = metrics.ProjectedForTarget is { } p ? Math.Round(p.TotalSeconds) : (double?)null,
                meetsTarget = metrics.MeetsTarget,
                processors = Environment.ProcessorCount,
            });
            File.AppendAllText(Path.Combine(logDirectory, FileName), line + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
        }
    }
}
