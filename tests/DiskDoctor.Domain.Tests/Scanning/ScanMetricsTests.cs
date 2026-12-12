using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.Domain.Tests.Scanning;

public sealed class ScanMetricsTests
{
    private static ScanMetrics Sample(TimeSpan elapsed, long bytes, long files = 1_000_000) =>
        new(@"C:\", DateTime.UnixEpoch, elapsed, files, 10_000, bytes, 8, true);

    [Fact]
    [Trait("Story", "NFR-2")]
    public void Projects_the_500_GB_target_from_the_measured_rate()
    {
        var m = Sample(TimeSpan.FromSeconds(60), 200L * 1000 * 1000 * 1000); // 200 GB in 1 min

        Assert.Equal(TimeSpan.FromSeconds(150), m.ProjectedForTarget);
        Assert.True(m.MeetsTarget);
        Assert.Equal(1_000_000 / 60.0, m.FilesPerSecond, 3);
        Assert.Contains("500 GB ≈ 2 min 30 s", m.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Slow_rate_misses_the_target()
    {
        var m = Sample(TimeSpan.FromMinutes(3), 100L * 1000 * 1000 * 1000); // 100 GB in 3 min → 15 min for 500 GB

        Assert.False(m.MeetsTarget);
    }

    [Theory]
    [InlineData(0.5, 10_000_000_000)] // under 1 s
    [InlineData(30, 500_000_000)] // under 1 GB
    public void Small_samples_make_no_projection(double seconds, long bytes)
    {
        var m = Sample(TimeSpan.FromSeconds(seconds), bytes);

        Assert.Null(m.ProjectedForTarget);
        Assert.Null(m.MeetsTarget);
        Assert.DoesNotContain("500 GB", m.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Zero_elapsed_does_not_divide_by_zero()
    {
        var m = Sample(TimeSpan.Zero, 0, 0);

        Assert.Equal(0, m.FilesPerSecond);
        Assert.Equal(0, m.BytesPerSecond);
    }

    [Fact]
    public async Task Built_from_a_real_scan_uses_its_counters()
    {
        var fs = new Support.FakeFileSystem().AddFile(@"C:\r\a.bin", 10).AddFile(@"C:\r\d\b.bin", 20);
        var progress = new ScanProgress();
        var scan = await new Scanner(fs, fs, new Support.ManualTimeProvider()).ScanAsync(@"C:\r", new ScanOptions(), progress, TestContext.Current.CancellationToken);

        var m = ScanMetrics.From(scan, progress, TimeSpan.FromSeconds(2), 4);

        Assert.Equal(2, m.Files);
        Assert.Equal(30, m.Bytes);
        Assert.Equal(2, m.Directories);
        Assert.True(m.Completed);
    }
}
