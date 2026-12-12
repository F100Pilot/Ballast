namespace DiskDoctor.Domain.FileSystem;

public enum DriveKind
{
    Fixed,
    Removable,
    Network,
    Optical,
    Other,
}

public sealed record DriveStatus(string Root, string Label, string FileSystem, DriveKind Kind, bool IsReady, long TotalBytes, long FreeBytes)
{
    public const double LowSpaceThreshold = 0.10;

    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);

    public double FreeFraction => TotalBytes <= 0 ? 0 : (double)FreeBytes / TotalBytes;

    /// <summary>US-1.1: alert when a ready drive has less than 10% free.</summary>
    public bool IsLowOnSpace => IsReady && TotalBytes > 0 && FreeFraction < LowSpaceThreshold;
}

/// <summary>Port: drive overview (US-1.1).</summary>
public interface IDriveProvider
{
    IReadOnlyList<DriveStatus> GetDrives();
}

/// <summary>Text of the "pouco espaço" notification raised by the scheduled scan; null when no drive is below 10 %.</summary>
public static class LowSpaceAlert
{
    public const string Title = "DiskDoctor: pouco espaço em disco";

    public static string? Build(IEnumerable<DriveStatus> drives)
    {
        ArgumentNullException.ThrowIfNull(drives);
        var low = drives.Where(d => d.IsLowOnSpace).OrderBy(d => d.FreeFraction).ToList();
        if (low.Count == 0)
        {
            return null;
        }

        var parts = low.Select(d => $"{d.Root.TrimEnd('\\')} tem {Common.ByteFormatter.Format(d.FreeBytes)} livres ({Common.ByteFormatter.FormatPercent(d.FreeFraction)})");
        return string.Join("; ", parts) + ". Abre o DiskDoctor para ver o que ocupa espaço.";
    }
}
