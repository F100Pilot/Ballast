using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Rules;

public sealed class RuleMatcherTests
{
    private readonly RuleMatcher _matcher = new(RuleLoader.LoadEmbedded(), new FakeEnvironment());

    [Theory]
    [InlineData(@"C:\Users\paulo\AppData\Local\uv\cache", true, "dev.uv.cache")]
    [InlineData(@"c:\users\PAULO\appdata\local\pip\cache", true, "dev.pip.cache")]
    [InlineData(@"C:\Windows", true, "os.windows")]
    [InlineData(@"D:\pagefile.sys", false, "os.pagefile")]
    [InlineData(@"D:\VMs\docker\disk.vhdx", false, "vm.disks")]
    [InlineData(@"C:\Users\paulo\AppData\Roaming\Claude\vm_bundles", true, "app.vm-bundles")]
    [InlineData(@"C:\Users\paulo\AppData\Local\CrashDumps\app.exe.123.dmp", false, "os.crashdumps")]
    public void Matches_expected_rule(string path, bool isDirectory, string expectedId) =>
        Assert.Equal(expectedId, _matcher.Match(path, isDirectory)?.Id);

    [Fact]
    public void File_rules_do_not_match_directories() => Assert.Null(_matcher.Match(@"D:\pagefile.sys", isDirectory: true));

    [Fact]
    public void Container_patterns_label_the_parent_directory() =>
        Assert.Equal("os.temp", _matcher.MatchForTree(@"C:\Users\paulo\AppData\Local\Temp")?.Id);

    [Fact]
    public void Protected_wins_over_safe_on_overlap()
    {
        var json = """
            { "schemaVersion": 1, "rulesVersion": "1.0.0", "rules": [
              { "id": "a.safe", "name": "S", "group": "temp", "classification": "SAFE", "explanation": "e", "regeneration": "r",
                "locate": { "paths": ["C:\\data\\*"] }, "target": "entries", "cleanup": { "method": "recycle" } },
              { "id": "a.protected", "name": "P", "group": "system", "classification": "PROTECTED", "explanation": "e", "regeneration": "r",
                "locate": { "paths": ["**\\*.vhdx"] }, "target": "files", "cleanup": { "method": "none" } } ] }
            """;
        var matcher = new RuleMatcher(RuleLoader.Parse(json).RuleSet!, new FakeEnvironment());

        Assert.Equal("a.protected", matcher.Match(@"C:\data\disk.vhdx", isDirectory: false)?.Id);
    }

    [Fact]
    public void Disabled_rules_and_undefined_variables_never_match()
    {
        Assert.Null(_matcher.Match(@"C:\ProgramData\NVIDIA Corporation\Downloader", isDirectory: true)); // disabled
        Assert.Equal("dev.hf.cache", _matcher.Match(@"C:\Users\paulo\.cache\huggingface\hub", isDirectory: true)?.Id); // HF_HOME undefined → fallback path
    }

    [Theory]
    [InlineData("*.dmp", "a.DMP", true)]
    [InlineData("a?c", "abc", true)]
    [InlineData("*cache*", "uv-cache-v1", true)]
    [InlineData("*.dmp", "a.dmp.txt", false)]
    [InlineData("", "a", false)]
    public void Segment_wildcards(string pattern, string text, bool expected) =>
        Assert.Equal(expected, GlobPattern.SegmentMatches(pattern, text));

    [Fact]
    public void Recursive_wildcard_matches_zero_or_more_segments()
    {
        var glob = new GlobPattern(@"**\vm_bundles");

        Assert.True(glob.IsMatch(@"C:\vm_bundles"));
        Assert.True(glob.IsMatch(@"C:\a\b\c\vm_bundles"));
        Assert.False(glob.IsMatch(@"C:\a\vm_bundles\x"));
        Assert.True(glob.HasRecursiveWildcard);
        Assert.Null(glob.ContainerPath);
    }
}

public sealed class GlobFastPathTests
{
    [Theory]
    [InlineData(@"C:\Windows", @"C:\Windows", true)]
    [InlineData(@"C:\Windows", @"c:\WINDOWS", true)]
    [InlineData(@"C:\Windows", @"C:\Windows\System32", false)]
    [InlineData(@"C:\Windows", @"C:\WindowsApps", false)]
    [InlineData(@"C:\Win", @"C:\Windows", false)]
    [InlineData(@"C:\", @"C:\", true)]
    [InlineData(@"C:\Users\*", @"C:\Users\paulo", true)]
    [InlineData(@"C:\Users\*", @"D:\Users\paulo", false)]
    [InlineData(@"C:\Users\*", @"C:\UsersX\paulo", false)]
    [InlineData(@"?:\pagefile.sys", @"D:\pagefile.sys", true)]
    [InlineData(@"**\*.vhdx", @"E:\vm\disk.VHDX", true)]
    public void Literal_prefix_fast_path_gives_the_same_answers(string pattern, string path, bool expected) =>
        Assert.Equal(expected, new GlobPattern(pattern).IsMatch(path));
}
