using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;

namespace DiskDoctor.App.Tests;

public sealed class DuplicatesTests
{
    [Fact]
    public Task Finds_copies_keeps_one_per_group_and_hands_the_rest_to_the_wizard() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));

        await main.Duplicates.SearchAsync(@"C:\Users\paulo");

        var video = main.Duplicates.Groups.Single(g => g.Files.Any(f => f.Name == "ferias-acores-2025.mp4"));
        Assert.Equal(3, video.Files.Count);
        Assert.EndsWith(@"Videos\ferias-acores-2025.mp4", video.Files[0].Path, StringComparison.Ordinal); // oldest first
        Assert.Same(video, main.Duplicates.Groups[0]); // largest waste first

        // Anti-accident: the last unselected copy cannot be selected.
        foreach (var f in video.Files)
        {
            f.IsSelected = true;
        }

        Assert.Equal(2, video.Files.Count(f => f.IsSelected));

        video.SelectCopiesCommand.Execute(null);
        Assert.False(video.Files[0].IsSelected);
        Assert.Equal("Limpar seleção (2)…", main.Duplicates.CleanSelectionLabel);

        main.Duplicates.CleanSelectionCommand.Execute(null);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(Section.Cleanup, main.Section);
        Assert.Equal(WizardStep.Review, main.Cleanup.Step);
        var category = Assert.Single(main.Cleanup.Categories);
        Assert.Equal(2, category.Items.Count);
    });
}
