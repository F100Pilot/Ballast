using DiskDoctor.Domain.FileSystem;

namespace DiskDoctor.Domain.Tests.Common;

public sealed class LowSpaceAlertTests
{
    private const long GB = 1024L * 1024 * 1024;

    [Fact]
    [Trait("Story", "US-1.1")]
    public void Lists_only_ready_drives_below_ten_percent_worst_first()
    {
        var text = LowSpaceAlert.Build(
        [
            new DriveStatus(@"C:\", "Windows", "NTFS", DriveKind.Fixed, true, 100 * GB, 8 * GB),
            new DriveStatus(@"D:\", "Dados", "NTFS", DriveKind.Fixed, true, 100 * GB, 50 * GB),
            new DriveStatus(@"E:\", "Jogos", "NTFS", DriveKind.Fixed, true, 100 * GB, 3 * GB),
            new DriveStatus(@"Z:\", string.Empty, string.Empty, DriveKind.Optical, false, 0, 0),
        ])!;

        Assert.StartsWith("E: tem", text, StringComparison.Ordinal);
        Assert.Contains("C: tem", text, StringComparison.Ordinal);
        Assert.DoesNotContain("D:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Z:", text, StringComparison.Ordinal);
        Assert.True(text.Length < 256); // fits a Windows notification
    }

    [Fact]
    public void No_low_drive_means_no_notification() =>
        Assert.Null(LowSpaceAlert.Build([new DriveStatus(@"C:\", "W", "NTFS", DriveKind.Fixed, true, 100 * GB, 40 * GB)]));
}
