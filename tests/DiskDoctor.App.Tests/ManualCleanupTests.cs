using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;
using DiskDoctor.Domain.Rules;

namespace DiskDoctor.App.Tests;

public sealed class ManualCleanupTests
{
    [Fact]
    [Trait("Story", "US-6.1")]
    public Task Selecting_in_analysis_opens_the_wizard_at_review_with_items_preselected() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        await main.Analysis.ScanAsync(@"C:\");
        main.Analysis.Current = main.Analysis.Current!.Children.First(c => c.Name == "Users").Children.First(c => c.Name == "paulo");
        Assert.False(main.Analysis.CleanSelectionCommand.CanExecute(null)); // nothing selected yet

        var videos = main.Analysis.Rows.First(r => r.FullPath?.EndsWith(@"\Videos", StringComparison.Ordinal) == true);
        var downloads = main.Analysis.Rows.First(r => r.FullPath?.EndsWith(@"\Downloads", StringComparison.Ordinal) == true);
        videos.IsSelected = true;
        downloads.IsSelected = true;
        Assert.Equal("Limpar seleção (2)…", main.Analysis.CleanSelectionLabel);
        Assert.True(main.Analysis.CleanSelectionCommand.CanExecute(null));

        await main.Cleanup.StartManualAsync(main.Analysis.SelectedPaths);
        main.Section = Section.Cleanup;

        Assert.Equal(WizardStep.Review, main.Cleanup.Step);
        var category = Assert.Single(main.Cleanup.Categories);
        Assert.True(category.Plan.Rule.IsManual);
        Assert.Equal(ManualSelection.RuleId, category.Plan.Rule.Id);
        Assert.Equal(2, category.SelectedCount);
        Assert.Equal("SELEÇÃO MANUAL", category.ClassificationLabel);
        Assert.False(category.CanExecute); // still needs "Revi a lista" + 3 s
    });

    [Fact]
    public Task Aggregate_row_cannot_be_selected() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        await main.Analysis.ScanAsync(@"C:\");
        var others = main.Analysis.Rows.FirstOrDefault(r => r.IsAggregate);
        if (others is not null)
        {
            others.IsSelected = true;
            Assert.False(others.IsSelected);
        }
    });

    [Theory]
    [InlineData(ColorMode.Type)]
    [InlineData(ColorMode.Age)]
    [InlineData(ColorMode.Category)]
    [Trait("Story", "US-10.1")]
    public Task Every_colour_mode_fills_the_legend(ColorMode mode) => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        await main.Analysis.ScanAsync(@"C:\");

        main.Analysis.ColorMode = mode;

        Assert.NotEmpty(main.Analysis.Legend);
        Assert.NotEmpty(main.Analysis.Treemap);
        Assert.False(string.IsNullOrEmpty(main.Analysis.ColorModeHint));
    });
}
