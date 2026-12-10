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
