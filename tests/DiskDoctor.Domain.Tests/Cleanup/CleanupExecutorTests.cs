using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Rules;

namespace DiskDoctor.Domain.Tests.Cleanup;

public sealed class CleanupExecutorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly CleanupTestBed _bed = new();

    private async Task<CategoryPlan> PlanTempAsync()
    {
        _bed.Fs.AddFile(@"C:\Users\paulo\AppData\Local\Temp\a.msi", 100, _bed.Days(10))
               .AddFile(@"C:\Users\paulo\AppData\Local\Temp\b.tmp", 50, _bed.Days(10));
        return await _bed.Planner.PlanAsync(CleanupTestBed.Rule("os.temp"), Ct);
    }

    [Fact]
    [Trait("Story", "US-6.4")]
    public async Task Recycles_only_selected_items_and_logs_each()
    {
        var plan = await PlanTempAsync();

        var result = await _bed.Executor.ExecuteAsync(plan, [@"C:\Users\paulo\AppData\Local\Temp\a.msi"], DeletionMode.RecycleBin, Ct);

        Assert.Equal(CategoryOutcome.Completed, result.Outcome);
        Assert.Equal([@"C:\Users\paulo\AppData\Local\Temp\a.msi"], _bed.Recycler.Recycled);
        Assert.Empty(_bed.Recycler.Deleted);
        Assert.True(_bed.Fs.Exists(@"C:\Users\paulo\AppData\Local\Temp\b.tmp"));
        var entry = Assert.Single(_bed.Log.Entries);
        Assert.Equal(ActionResult.Recycled, entry.Result);
        Assert.Equal("os.temp", entry.RuleId);
        Assert.Equal(100, entry.FreedBytes);
    }

    [Fact]
    [Trait("Critical", "US-6.5")]
    public async Task Given_denied_path_chosen_by_user_When_cleaning_Then_refused_and_logged()
    {
        var plan = await PlanTempAsync();
        _bed.Fs.AddFile(@"C:\Windows\System32\kernel32.dll", 1);

        var result = await _bed.Executor.ExecuteAsync(plan, [@"C:\Windows\System32\kernel32.dll"], DeletionMode.Permanent, Ct);

        Assert.Empty(_bed.Recycler.Recycled);
        Assert.Empty(_bed.Recycler.Deleted);
        Assert.True(_bed.Fs.Exists(@"C:\Windows\System32\kernel32.dll"));
        Assert.Equal(CategoryOutcome.Refused, result.Outcome);
        var entry = Assert.Single(_bed.Log.Entries);
        Assert.Equal(ActionResult.Denied, entry.Result);
        Assert.Equal(@"C:\Windows\System32\kernel32.dll", entry.Path);
    }

    [Fact]
    [Trait("Critical", "US-6.5")]
    public async Task Given_rule_item_that_resolves_into_denied_path_When_cleaning_Then_refused_and_logged()
    {
        var plan = await PlanTempAsync();
        // The item was swapped for a junction into Windows after the dry-run (TOCTOU).
        _bed.Canonicalizer.Overrides[@"C:\Users\paulo\AppData\Local\Temp\a.msi"] = @"C:\Windows\System32";

        var result = await _bed.Executor.ExecuteAsync(plan, [@"C:\Users\paulo\AppData\Local\Temp\a.msi"], DeletionMode.RecycleBin, Ct);

        Assert.Empty(_bed.Recycler.Recycled);
        Assert.Equal(ActionResult.Denied, Assert.Single(result.Items).Result);
        Assert.Equal(ActionResult.Denied, Assert.Single(_bed.Log.Entries).Result);
    }

    [Fact]
    [Trait("Critical", "US-6.5")]
    public async Task Protected_rule_is_refused_even_if_a_plan_is_forged()
    {
        _bed.Fs.AddFile(@"D:\vm\disk.vhdx", 10);
        var plan = new CategoryPlan(
            CleanupTestBed.Rule("vm.disks"), CleanupMethod.Recycle, null, null, [], [new CleanupItem(@"D:\vm\disk.vhdx", false, 10, 10, DateTime.UnixEpoch, false, true, false)], [], []);

        var result = await _bed.Executor.ExecuteAsync(plan, [@"D:\vm\disk.vhdx"], DeletionMode.RecycleBin, Ct);

        Assert.Equal(CategoryOutcome.Refused, result.Outcome);
        Assert.Empty(_bed.Recycler.Recycled);
        Assert.Equal(ActionResult.Denied, Assert.Single(_bed.Log.Entries).Result);
    }

    [Fact]
    [Trait("Critical", "US-7.1")]
    public async Task Given_process_with_cache_open_When_cleaning_Then_shows_pid_and_command_line_and_nothing_is_deleted()
    {
        _bed.Fs.AddFile(@"C:\Users\paulo\AppData\Local\uv\cache\archive\python.exe", 100, _bed.Days(10));
        _bed.Commands.Executables["uv"] = @"C:\tools\uv.exe";
        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("dev.uv.cache"), Ct);
        _bed.Commands.Executed.Clear(); // the dry-run itself runs "uv cache dir"
        _bed.Locks.Lockers.Add(new LockingProcess(18244, "uvx.exe", @"C:\tools\uvx.exe", "uvx blender-mcp", 4000, "claude.exe", LockReason.CommandLineReference));

        var result = await _bed.Executor.ExecuteAsync(plan, plan.Items.Select(i => i.Path).ToList(), DeletionMode.RecycleBin, Ct);

        Assert.Equal(CategoryOutcome.Blocked, result.Outcome);
        var locker = Assert.Single(result.Lockers);
        Assert.Equal(18244, locker.ProcessId);
        Assert.Equal("uvx blender-mcp", locker.CommandLine);
        Assert.Empty(_bed.Commands.Executed);
        Assert.Empty(_bed.Recycler.Recycled);
        Assert.True(_bed.Fs.Exists(@"C:\Users\paulo\AppData\Local\uv\cache\archive\python.exe"));
        Assert.All(_bed.Log.Entries, e => Assert.Equal(ActionResult.Blocked, e.Result));
        Assert.Empty(_bed.Locks.Terminated);
        Assert.Contains("uv", Assert.Single(_bed.Locks.Queries).ToolExecutableNames);
    }

    [Fact]
    [Trait("Story", "US-6.3")]
    public async Task Runs_official_command_and_measures_freed_space()
    {
        _bed.Fs.AddFile(@"C:\Users\paulo\AppData\Local\uv\cache\a", 100, _bed.Days(10));
        _bed.Commands.Executables["uv"] = @"C:\tools\uv.exe";
        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("dev.uv.cache"), Ct);
        _bed.Commands.Executed.Clear(); // the dry-run itself runs "uv cache dir"
        _bed.Commands.OnRun = () => _bed.FreeSpace.Free += 80;

        var result = await _bed.Executor.ExecuteAsync(plan, plan.Items.Select(i => i.Path).ToList(), DeletionMode.RecycleBin, Ct);

        Assert.Equal(CategoryOutcome.Completed, result.Outcome);
        Assert.Equal(["uv.exe cache clean"], _bed.Commands.Executed);
        Assert.Equal(80, result.FreedBytes);
        Assert.Equal(ActionResult.CommandSucceeded, Assert.Single(_bed.Log.Entries).Result);
    }

    [Fact]
    public async Task Command_is_not_run_if_the_executable_changed_since_the_preview()
    {
        _bed.Fs.AddFile(@"C:\Users\paulo\AppData\Local\uv\cache\a", 100, _bed.Days(10));
        _bed.Commands.Executables["uv"] = @"C:\tools\uv.exe";
        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("dev.uv.cache"), Ct);
        _bed.Commands.Executed.Clear(); // the dry-run itself runs "uv cache dir"
        _bed.Commands.Executables["uv"] = @"C:\Users\paulo\Downloads\uv.exe";

        var result = await _bed.Executor.ExecuteAsync(plan, plan.Items.Select(i => i.Path).ToList(), DeletionMode.RecycleBin, Ct);

        Assert.Equal(CategoryOutcome.Refused, result.Outcome);
        Assert.Empty(_bed.Commands.Executed);
    }

    [Fact]
    public async Task Failed_command_is_reported()
    {
        _bed.Fs.AddFile(@"C:\Users\paulo\AppData\Local\uv\cache\a", 100, _bed.Days(10));
        _bed.Commands.Executables["uv"] = @"C:\tools\uv.exe";
        _bed.Commands.Results["uv.exe cache clean"] = new CommandResult(2, string.Empty, "lock held", false);
        var plan = await _bed.Planner.PlanAsync(CleanupTestBed.Rule("dev.uv.cache"), Ct);
        _bed.Commands.Executed.Clear(); // the dry-run itself runs "uv cache dir"

        var result = await _bed.Executor.ExecuteAsync(plan, plan.Items.Select(i => i.Path).ToList(), DeletionMode.RecycleBin, Ct);

        Assert.Equal(CategoryOutcome.Failed, result.Outcome);
        Assert.Equal("lock held", result.CommandOutput!.StandardError);
        Assert.Equal(ActionResult.CommandFailed, Assert.Single(_bed.Log.Entries).Result);
    }

    [Fact]
    public async Task Item_outside_the_reviewed_plan_is_skipped()
    {
        var plan = await PlanTempAsync();
        _bed.Fs.AddFile(@"D:\other\file.bin", 5);

        var result = await _bed.Executor.ExecuteAsync(plan, [@"D:\other\file.bin"], DeletionMode.RecycleBin, Ct);

        Assert.Empty(_bed.Recycler.Recycled);
        Assert.Equal(ActionResult.Skipped, Assert.Single(result.Items).Result);
    }

    [Fact]
    public async Task Item_that_disappeared_is_skipped_and_failures_are_partial()
    {
        var plan = await PlanTempAsync();
        _bed.Fs.Remove(@"C:\Users\paulo\AppData\Local\Temp\b.tmp");
        _bed.Recycler.FailOn.Add(@"C:\Users\paulo\AppData\Local\Temp\a.msi");

        var result = await _bed.Executor.ExecuteAsync(plan, plan.Items.Select(i => i.Path).ToList(), DeletionMode.RecycleBin, Ct);

        Assert.Equal(CategoryOutcome.Failed, result.Outcome);
        Assert.Contains(result.Items, i => i.Result == ActionResult.Skipped);
        Assert.Contains(result.Items, i => i.Result == ActionResult.Error);
    }

    [Fact]
    [Trait("Story", "US-6.4")]
    public async Task Permanent_mode_deletes_instead_of_recycling()
    {
        var plan = await PlanTempAsync();

        await _bed.Executor.ExecuteAsync(plan, [@"C:\Users\paulo\AppData\Local\Temp\b.tmp"], DeletionMode.Permanent, Ct);

        Assert.Equal([@"C:\Users\paulo\AppData\Local\Temp\b.tmp"], _bed.Recycler.Deleted);
        Assert.Equal(ActionResult.Deleted, Assert.Single(_bed.Log.Entries).Result);
    }
}
