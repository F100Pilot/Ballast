using DiskDoctor.Domain.Reporting;
using DiskDoctor.Domain.Snapshots;

namespace DiskDoctor.Domain.Tests.Reporting;

[Trait("Story", "US-9.1")]
public sealed class ReportBuilderTests
{
    private static ReportInput Input(string path) => new(
        new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc),
        "0.1.0",
        [new DriveSample(DateTime.UtcNow, @"C:\", 1000, 50), new DriveSample(DateTime.UtcNow, @"D:\", 1000, 600)],
        new SnapshotHeader(1, @"C:\", DateTime.UtcNow, DateTime.UtcNow, 10, 900, 500, 0, 0, "0.1.0", "1.0.0"),
        [new FolderSize(path, 1, 400, 400, 3)],
        [new LargeFileRecord(path + @"\big.iso", 300, DateTime.UtcNow, 1)],
        new SnapshotComparison([new FolderDelta(path, 100, 400, ChangeKind.Changed)], [], 300),
        []);

    [Fact]
    [Trait("Threat", "T4")]
    public void Html_encodes_hostile_file_names_and_has_no_script()
    {
        var html = ReportBuilder.BuildHtml(Input(@"C:\x\<script>alert(1)</script>&"));

        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("Content-Security-Policy", html, StringComparison.Ordinal);
        Assert.DoesNotContain("http://", html, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_report_contains_state_growth_and_low_space_alert()
    {
        var text = ReportBuilder.BuildText(Input(@"C:\Users\paulo"));

        Assert.Contains("POUCO ESPAÇO", text, StringComparison.Ordinal);
        Assert.Contains("Crescimento", text, StringComparison.Ordinal);
        Assert.Contains(@"C:\Users\paulo\big.iso", text, StringComparison.Ordinal);
    }
}
