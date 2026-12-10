using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Rules;

namespace DiskDoctor.Domain.Tests.Cleanup;

public sealed class CleanupPlannerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly CleanupTestBed _bed = new();

    [Fact]
    [Trait("Story", "US-6.3")]
    public async Task Official_command_is_preferred_and_location_comes_from_the_tool()
    {
        _bed.Fs.AddFile(@"D:\uvcache\wheels\a.whl", 500);
        _bed.Commands.Executables["uv"] = @"C:\Users\paulo\.local\bin\uv.exe";
        _bed.Commands.Results["uv.exe cache dir"] = new CommandResult(0, "D:\\uvcache\r\n", string.Empty, false);

        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("dev.uv.cache"), Ct);

        Assert.Equal(CleanupMethod.Command, plan.Method);
        Assert.Equal("uv cache clean", plan.Command!.DisplayText);
        Assert.Equal(@"C:\Users\paulo\.local\bin\uv.exe", plan.ResolvedExecutable);
        var item = Assert.Single(plan.Items);
        Assert.Equal(@"D:\uvcache", item.Path);
        Assert.Equal(500, item.ApparentBytes);
        Assert.True(plan.HasWarning(PlanWarningKind.WholeCacheCommand));
    }

    [Fact]
    [Trait("Story", "US-6.3")]
    public async Task Missing_tool_without_fallback_makes_category_not_actionable()
    {
        _bed.Fs.AddFile(@"C:\Users\paulo\AppData\Local\uv\cache\a", 10);

        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("dev.uv.cache"), Ct);

        Assert.Equal(CleanupMethod.None, plan.Method);
        Assert.False(plan.IsActionable);
        Assert.True(plan.HasWarning(PlanWarningKind.ToolMissing));
    }

    [Fact]
    [Trait("Story", "US-6.3")]
    public async Task Missing_tool_with_recycle_fallback_lists_cache_contents()
    {
        _bed.Fs.AddFile(@"C:\Users\paulo\AppData\Local\pip\Cache\http\x", 30).AddFile(@"C:\Users\paulo\AppData\Local\pip\Cache\wheels\y", 70);

        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("dev.pip.cache"), Ct);

        Assert.Equal(CleanupMethod.Recycle, plan.Method);
        Assert.Equal(["wheels", "http"], plan.Items.Select(i => Domain.Common.WinPath.GetName(i.Path)));
        Assert.Equal(100, plan.TotalApparentBytes);
        Assert.True(plan.HasWarning(PlanWarningKind.ToolMissing));
    }

    [Fact]
    [Trait("Story", "US-6.1")]
    public async Task Min_age_excludes_recent_temp_items()
    {
        _bed.Fs.AddFile(@"C:\Users\paulo\AppData\Local\Temp\old.msi", 10, _bed.Days(3))
               .AddFile(@"C:\Users\paulo\AppData\Local\Temp\fresh.tmp", 10, _bed.Time.GetUtcNow().UtcDateTime.AddHours(-1));

        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("os.temp"), Ct);

        Assert.Equal(@"C:\Users\paulo\AppData\Local\Temp\old.msi", Assert.Single(plan.Items).Path);
        Assert.True(plan.HasWarning(PlanWarningKind.TooNewExcluded));
    }

    [Fact]
    [Trait("Story", "US-10.3")]
    public async Task Review_items_are_never_preselected_and_recent_ones_are_flagged()
    {
        _bed.Time.Now = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        _bed.Fs.AddFile(@"C:\Users\paulo\Downloads\setup.exe", 100, _bed.Days(400))
               .AddFile(@"C:\Users\paulo\Downloads\recent.pdf", 5, _bed.Days(1));
        var rule = CleanupTestBed.Rule("user.downloads.old") with { MinAgeHours = 0 };

        var plan = await _bed.Planner.PlanAsync(rule, Ct);

        Assert.All(plan.Items, i => Assert.False(i.SelectedByDefault));
        Assert.True(plan.Items.Single(i => i.Path.EndsWith("recent.pdf", StringComparison.Ordinal)).IsRecent);
        Assert.True(plan.HasWarning(PlanWarningKind.RecentItems));
    }

    [Fact]
    [Trait("Critical", "US-6.5")]
    public async Task Rule_that_includes_a_denied_path_excludes_it_from_the_plan()
    {
        _bed.Fs.AddFile(@"C:\Windows\Temp\x.log", 10).AddFile(@"C:\Windows\notepad.exe", 1);
        var rule = CleanupTestBed.CustomRule(@"C:\Windows\*");

        var plan = await _bed.Planner.PlanAsync(rule, Ct);

        Assert.Empty(plan.Items);
        Assert.Equal(2, plan.Excluded.Count);
        Assert.All(plan.Excluded, e => Assert.StartsWith("Protegido", e.Reason, StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Critical", "US-2.4")]
    public async Task Hardlinked_items_are_not_reclaimable_and_warn()
    {
        _bed.Fs.AddFile(@"C:\data\cache\pkg.whl", 1000).AddHardLink(@"C:\venv\pkg.whl", @"C:\data\cache\pkg.whl");
        var rule = CleanupTestBed.CustomRule(@"C:\data\cache\*");

        var plan = await _bed.Planner.PlanAsync(rule, Ct);

        Assert.Equal(1000, plan.TotalApparentBytes);
        Assert.Equal(0, plan.TotalReclaimableBytes);
        Assert.True(plan.HasWarning(PlanWarningKind.SharedByHardlinks));
    }

    [Fact]
    public async Task Links_and_cloud_only_entries_are_excluded()
    {
        _bed.Fs.AddJunction(@"C:\data\cache\link", @"C:\Windows")
               .AddFile(@"C:\data\cache\cloud.bin", 10, attributes: FileSystem.FileAttributeBits.Offline);

        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.CustomRule(@"C:\data\cache\*"), Ct);

        Assert.Empty(plan.Items);
        Assert.Equal(2, plan.Excluded.Count);
        Assert.True(plan.HasWarning(PlanWarningKind.NothingFound));
    }

    [Fact]
    public async Task Protected_rule_is_planned_as_not_actionable()
    {
        _bed.Fs.AddFile(@"C:\Windows\a", 1);

        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("os.windows"), Ct);

        Assert.Equal(CleanupMethod.None, plan.Method);
        Assert.False(plan.IsActionable);
    }

    [Fact]
    public async Task Large_items_and_admin_hints_are_flagged()
    {
        _bed.Fs.AddFile(@"C:\Users\paulo\AppData\Local\CrashDumps\big.dmp", CleanupPlanner.LargeItemThreshold, _bed.Days(30));

        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("os.crashdumps"), Ct);

        Assert.True(Assert.Single(plan.Items).IsLarge);
        Assert.True(plan.HasWarning(PlanWarningKind.LargeItems));
        Assert.True(plan.HasWarning(PlanWarningKind.MayRequireAdmin));
    }
}
