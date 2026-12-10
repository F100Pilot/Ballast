using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Scanning;
using DiskDoctor.Domain.Suggestions;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Suggestions;

[Trait("Story", "US-10.2")]
public sealed class SuggestionEngineTests
{
    private const long GB = 1024L * 1024 * 1024;

    private static async Task<IReadOnlyList<Suggestion>> Suggest(FakeFileSystem fs)
    {
        var env = new FakeEnvironment();
        var time = new ManualTimeProvider();
        var scan = await new Scanner(fs, fs, time).ScanAsync(@"C:\", new ScanOptions(), null, TestContext.Current.CancellationToken);
        var rules = RuleLoader.LoadEmbedded();
        return new SuggestionEngine(rules, new RuleMatcher(rules, env), time).Build(scan);
    }

    [Fact]
    public async Task Ranks_cleanup_suggestions_by_reclaimable_and_flags_hardlinks()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\Users\paulo\AppData\Local\uv\cache\a.whl", 3 * GB)
            .AddHardLink(@"C:\proj\.venv\a.whl", @"C:\Users\paulo\AppData\Local\uv\cache\a.whl")
            .AddFile(@"C:\Users\paulo\AppData\Local\uv\cache\b.whl", 1 * GB)
            .AddFile(@"C:\Users\paulo\AppData\Local\pip\Cache\c.whl", 2 * GB);

        var suggestions = await Suggest(fs);

        var cleanup = suggestions.Where(s => s.Kind == SuggestionKind.Cleanup).ToList();
        Assert.Equal(["dev.pip.cache", "dev.uv.cache"], cleanup.Select(s => s.Rule.Id));
        var uv = cleanup[1];
        Assert.Equal(4 * GB, uv.EstimatedApparentBytes);
        Assert.Equal(1 * GB, uv.EstimatedReclaimableBytes);
        Assert.Contains(SuggestionWarning.SharedByHardlinks, uv.Warnings);
        Assert.Contains(SuggestionWarning.Estimate, uv.Warnings);
    }

    [Fact]
    public async Task Protected_items_appear_only_as_advice_with_text()
    {
        var fs = new FakeFileSystem()
            .AddFile(@"C:\pagefile.sys", 16 * GB)
            .AddFile(@"C:\data\docker.vhdx", 40 * GB);

        var suggestions = await Suggest(fs);

        Assert.All(suggestions, s => Assert.Equal(SuggestionKind.Advice, s.Kind));
        Assert.Contains(suggestions, s => s.Rule.Id == "os.pagefile" && s.Advice is not null);
        Assert.Contains(suggestions, s => s.Rule.Id == "vm.disks" && s.EstimatedApparentBytes == 40 * GB);
    }

    [Fact]
    public async Task Small_categories_are_not_suggested()
    {
        var fs = new FakeFileSystem().AddFile(@"C:\Users\paulo\AppData\Local\pip\Cache\c.whl", 10);

        Assert.Empty(await Suggest(fs));
    }

    [Fact]
    public async Task Container_rules_use_the_container_size_as_estimate()
    {
        var fs = new FakeFileSystem().AddFile(@"C:\Users\paulo\AppData\Local\Temp\setup.msi", 2 * GB);

        var temp = Assert.Single(await Suggest(fs));

        Assert.Equal("os.temp", temp.Rule.Id);
        Assert.Equal(2 * GB, temp.EstimatedApparentBytes);
    }
}

[Trait("Story", "US-5.2")]
public sealed class StaleProfileSuggestionTests
{
    [Fact]
    public async Task Stale_profiles_exclude_current_and_special_profiles_and_recent_ones()
    {
        const long GB = 1024L * 1024 * 1024;
        var old = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var fs = new FakeFileSystem()
            .AddFile(@"C:\Users\paulo\NTUSER.DAT", 5 * GB, old) // current profile (excluded even if old)
            .AddFile(@"C:\Users\Public\big.bin", 5 * GB, old)
            .AddFile(@"C:\Users\olduser\NTUSER.DAT", 3 * GB, old)
            .AddFile(@"C:\Users\active\NTUSER.DAT", 3 * GB, new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc));
        var env = new FakeEnvironment();
        var time = new ManualTimeProvider();
        var scan = await new Scanner(fs, fs, time).ScanAsync(@"C:\", new ScanOptions(), null, TestContext.Current.CancellationToken);
        var rules = RuleLoader.LoadEmbedded();

        var stale = Assert.Single(new SuggestionEngine(rules, new RuleMatcher(rules, env), time).Build(scan), s => s.Rule.Id == "os.profiles.stale");

        Assert.Equal(3 * GB, stale.EstimatedApparentBytes);
        Assert.Equal([@"C:\Users\olduser"], stale.Locations);
        Assert.Equal(SuggestionKind.Advice, stale.Kind);
    }
}
