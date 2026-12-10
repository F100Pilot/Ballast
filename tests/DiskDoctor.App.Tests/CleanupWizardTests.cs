using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;
using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Rules;

namespace DiskDoctor.App.Tests;

/// <summary>Anti-accident behaviour of the cleanup wizard (US-10.3, US-6.x, US-7.x) on the demo backend.</summary>
public sealed class CleanupWizardTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static async Task<(MainViewModel Main, Clock Clock)> ScannedAsync()
    {
        var clock = new Clock();
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create(clock)));
        await main.Analysis.ScanAsync(@"C:\");
        return (main, clock);
    }

    [Fact]
    [Trait("Story", "US-10.3")]
    public Task Nothing_is_preselected_and_preview_needs_a_selection() => UiThread.RunAsync(async () =>
    {
        var (main, _) = await ScannedAsync();
        var cleanup = main.Cleanup;

        Assert.NotEmpty(cleanup.Cards);
        Assert.All(cleanup.Cards, c => Assert.False(c.IsSelected));
        Assert.False(cleanup.PreviewCommand.CanExecute(null));
        Assert.Equal(WizardStep.Choose, cleanup.Step);
    });

    [Fact]
    [Trait("Story", "US-10.3")]
    public Task Review_items_start_unchecked_and_execute_waits_for_acknowledgement_and_delay() => UiThread.RunAsync(async () =>
    {
        var (main, clock) = await ScannedAsync();
        var cleanup = main.Cleanup;
        cleanup.Cards.Single(c => c.Rule.Id == "user.downloads.old").IsSelected = true;
        cleanup.Cards.Single(c => c.Rule.Id == "os.temp").IsSelected = true;

        await cleanup.PreviewAsync();

        Assert.Equal(WizardStep.Review, cleanup.Step);
        var downloads = cleanup.Categories.Single(c => c.Plan.Rule.Id == "user.downloads.old");
        Assert.NotEmpty(downloads.Items);
        Assert.All(downloads.Items, i => Assert.False(i.IsSelected));
        Assert.False(downloads.SelectAllSafeCommand.CanExecute(null)); // REVIEW: one by one only
        downloads.ExecuteCommand.Execute(null); // nothing selected and not confirmed: must be a no-op
        Assert.Equal(CategoryState.Pending, downloads.State);

        var temp = cleanup.Categories.Single(c => c.Plan.Rule.Id == "os.temp");
        Assert.False(temp.CanExecute); // not acknowledged
        temp.Acknowledged = true;
        Assert.False(temp.CanExecute); // 3 s delay
        clock.Now += TimeSpan.FromSeconds(3.1);
        Assert.True(temp.CanExecute);

        temp.Permanent = true; // switching mode resets acknowledgement
        Assert.False(temp.CanExecute);
        temp.Acknowledged = true;
        clock.Now += TimeSpan.FromSeconds(4);
        Assert.False(temp.CanExecute);
        temp.TypedConfirmation = "ELIMINAR";
        Assert.True(temp.CanExecute);
    });

    [Fact]
    [Trait("Critical", "US-7.1")]
    public Task Locked_uv_cache_shows_processes_and_deletes_nothing_until_each_is_terminated_explicitly() => UiThread.RunAsync(async () =>
    {
        var (main, clock) = await ScannedAsync();
        var cleanup = main.Cleanup;
        cleanup.Cards.Single(c => c.Rule.Id == "dev.uv.cache").IsSelected = true;
        await cleanup.PreviewAsync();
        var uv = cleanup.Categories.Single();
        Assert.Equal(CleanupMethod.Command, uv.Plan.Method);
        Assert.Equal(1, uv.SelectedCount); // SAFE category chosen by the user: its item is selected
        uv.Acknowledged = true;
        clock.Now += TimeSpan.FromSeconds(5);
        Assert.True(uv.CanExecute);

        uv.ExecuteCommand.Execute(null);
        await WaitUntil(() => uv.State != CategoryState.Running && uv.State != CategoryState.Pending);

        Assert.Equal(CategoryState.Blocked, uv.State);
        Assert.Contains(uv.Lockers, l => l.Pid == "18244" && l.CommandLine == "uvx blender-mcp");
        Assert.Null(uv.Result!.CommandOutput); // the official command never ran

        var first = uv.Lockers[0];
        Assert.False(first.ConfirmTerminateCommand.CanExecute(null)); // needs the first click
        first.AskTerminateCommand.Execute(null);
        first.ConfirmTerminateCommand.Execute(null);
        Assert.True(first.IsTerminated);
        Assert.False(uv.Lockers[1].IsTerminated); // other processes untouched

        foreach (var l in uv.Lockers.Skip(1))
        {
            l.AskTerminateCommand.Execute(null);
            l.ConfirmTerminateCommand.Execute(null);
        }

        uv.ExecuteCommand.Execute(null);
        await WaitUntil(() => uv.State == CategoryState.Done);
        Assert.Equal(CategoryOutcome.Completed, uv.Result!.Outcome);
    });

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(25);
        }

        Assert.True(condition());
    }
}
