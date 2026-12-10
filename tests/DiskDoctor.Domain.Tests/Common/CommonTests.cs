using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Common;

public sealed class CommonTests
{
    [Theory]
    [InlineData(0, "0\u00A0B")]
    [InlineData(1023, "1023\u00A0B")]
    [InlineData(1536, "1,5\u00A0KB")]
    [InlineData(24L * 1024 * 1024 * 1024 + 107374182, "24,1\u00A0GB")]
    [InlineData(150L * 1024 * 1024 * 1024, "150\u00A0GB")]
    [InlineData(-2048, "\u22122,0\u00A0KB")]
    public void Formats_bytes_in_pt_pt(long bytes, string expected) => Assert.Equal(expected, ByteFormatter.Format(bytes));

    [Fact]
    public void Formats_signed_counts_and_percent()
    {
        Assert.Equal("+1,0\u00A0KB", ByteFormatter.FormatSigned(1024));
        Assert.Equal("1\u00A0234\u00A0567", ByteFormatter.FormatCount(1234567));
        Assert.Equal("5,0\u00A0%", ByteFormatter.FormatPercent(0.05));
        Assert.Equal("50\u00A0%", ByteFormatter.FormatPercent(0.5));
    }

    [Theory]
    [InlineData(@"c:\a\b\", @"C:\a\b")]
    [InlineData(@"C:\a\.\b\..\c", @"C:\a\c")]
    [InlineData(@"\\?\C:\x", @"C:\x")]
    [InlineData(@"\\?\UNC\srv\share\x", @"\\srv\share\x")]
    [InlineData(@"C:", @"C:\")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData(@"C:foo", null)]
    [InlineData(@"\\srv", null)]
    [InlineData(@"a\b", null)]
    [InlineData(@"C:\a\..\..", null)]
    [InlineData(@"C:\ . \x", null)]
    public void Normalizes_paths(string input, string? expected) => Assert.Equal(expected, WinPath.Normalize(input));

    [Fact]
    public void Path_relations()
    {
        Assert.True(WinPath.IsSameOrUnder(@"C:\a\b", @"C:\A"));
        Assert.True(WinPath.IsSameOrUnder(@"C:\a", @"C:\"));
        Assert.False(WinPath.IsSameOrUnder(@"C:\ab", @"C:\a"));
        Assert.Equal(@"C:\", WinPath.GetParent(@"C:\Users"));
        Assert.Null(WinPath.GetParent(@"C:\"));
        Assert.Equal(2, WinPath.Depth(@"C:\a\b"));
        Assert.Equal("b", WinPath.GetName(@"C:\a\b\"));
    }

    [Fact]
    public void Expands_environment_variables_or_returns_null()
    {
        var env = new FakeEnvironment();

        Assert.Equal(@"C:\Users\paulo\AppData\Local\uv", EnvironmentExpander.Expand(@"%LOCALAPPDATA%\uv", env));
        Assert.Null(EnvironmentExpander.Expand(@"%HF_HOME%\hub", env));
        Assert.Null(EnvironmentExpander.Expand(@"%broken\x", env));
        Assert.Equal("plain", EnvironmentExpander.Expand("plain", env));
    }

    [Fact]
    public void Path_expander_resolves_wildcards_against_the_filesystem()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\d\a.dmp", 1).AddFile(@"C:\d\b.dmp", 1).AddFile(@"C:\d\c.txt", 1).AddFile(@"C:\e\sub\x.dmp", 1);

        Assert.Equal(2, PathExpander.Expand(@"C:\d\*.dmp", fs).Count);
        Assert.Single(PathExpander.Expand(@"C:\*\sub\*.dmp", fs));
        Assert.Empty(PathExpander.Expand(@"C:\missing\*", fs));
        Assert.Empty(PathExpander.Expand(@"**\*.dmp", fs));
        Assert.Empty(PathExpander.Expand(@"?:\pagefile.sys", fs));
    }
}

[Trait("Story", "US-1.1")]
public sealed class DriveStatusTests
{
    [Theory]
    [InlineData(1000, 99, true, true)]
    [InlineData(1000, 100, true, false)]
    [InlineData(1000, 5, false, false)]
    [InlineData(0, 0, true, false)]
    public void Low_space_alert_below_ten_percent_on_ready_drives(long total, long free, bool ready, bool expected) =>
        Assert.Equal(expected, new FileSystem.DriveStatus(@"C:\", "x", "NTFS", FileSystem.DriveKind.Fixed, ready, total, free).IsLowOnSpace);
}

public sealed class PercentFormattingTests
{
    [Theory]
    [InlineData(0.0, "0 %")]
    [InlineData(-1.0, "0 %")]
    [InlineData(0.0004, "< 0,1 %")]
    [InlineData(0.001, "0,1 %")]
    [InlineData(0.0567, "5,7 %")]
    [InlineData(0.3449, "34 %")]
    [InlineData(1.0, "100 %")]
    public void Formats_percentages_in_pt_pt(double fraction, string expected) =>
        Assert.Equal(expected, ByteFormatter.FormatPercent(fraction));

    [Fact]
    public void Share_handles_unknown_totals()
    {
        Assert.Equal("25 %", ByteFormatter.FormatShare(250, 1000));
        Assert.Equal("—", ByteFormatter.FormatShare(250, 0));
    }
}
