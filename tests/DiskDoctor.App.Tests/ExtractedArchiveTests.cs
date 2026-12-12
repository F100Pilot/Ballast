using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Suggestions;

namespace DiskDoctor.App.Tests;

public sealed class ExtractedArchiveTests
{
    [Fact]
    [Trait("Story", "US-5.3")]
    public Task Extracted_archive_is_a_review_card_and_nothing_starts_selected() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        await main.Analysis.ScanAsync(@"C:\");

        var card = main.Cleanup.Cards.Single(c => c.Rule.Id == ExtractedArchiveDetector.RuleId);
        Assert.Equal(Classification.Review, card.Rule.Classification);
        Assert.Contains(card.Suggestion.Locations, l => l.EndsWith("dataset-coco-2017.7z", StringComparison.Ordinal));
        Assert.DoesNotContain(card.Suggestion.Locations, l => l.EndsWith(".rar", StringComparison.Ordinal)); // no extracted folder

        card.IsSelected = true;
        await main.Cleanup.PreviewAsync();
        var category = main.Cleanup.Categories.Single(c => c.Plan.Rule.Id == ExtractedArchiveDetector.RuleId);
        Assert.Contains(category.Items, i => i.Path.EndsWith("dataset-coco-2017.7z", StringComparison.Ordinal));
        Assert.Equal(0, category.SelectedCount); // REVIEW: one by one
    });
}
