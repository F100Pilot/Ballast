using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using DiskDoctor.Domain.Cleanup;

namespace DiskDoctor.Persistence;

/// <summary>
/// Append-only JSON Lines action log, one file per month (architecture.md §8). Records what, how much,
/// when and the result; never file contents (NFR-4).
/// </summary>
public sealed class JsonlActionLog : IActionLog
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _directory;
    private readonly string _appVersion;
    private readonly Lock _gate = new();

    public JsonlActionLog(string directory, string appVersion)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _directory = directory;
        _appVersion = appVersion;
        Directory.CreateDirectory(directory);
    }

    public string CurrentFile(DateTime utc) =>
        Path.Combine(_directory, "actions-" + utc.ToString("yyyyMM", CultureInfo.InvariantCulture) + ".jsonl");

    public void Append(ActionLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var line = JsonSerializer.Serialize(new LogLine(entry, _appVersion), Options);
        lock (_gate)
        {
            File.AppendAllText(CurrentFile(entry.TimestampUtc), line + "\n");
        }
    }

    private sealed record LogLine(
        DateTime Ts,
        Guid ActionId,
        string RuleId,
        string Path,
        string Method,
        long EstimatedBytes,
        long? FreedBytes,
        ActionResult Result,
        int? ErrorCode,
        string? Detail,
        string AppVersion)
    {
        public LogLine(ActionLogEntry e, string appVersion)
            : this(e.TimestampUtc, e.ActionId, e.RuleId, e.Path, e.Method, e.EstimatedBytes, e.FreedBytes, e.Result, e.ErrorCode, e.Detail, appVersion)
        {
        }
    }
}
