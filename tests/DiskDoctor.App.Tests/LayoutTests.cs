using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;
using DiskDoctor.App.Views;

namespace DiskDoctor.App.Tests;

/// <summary>Regression for "letras encavalitadas": every drive card value must fit its column untrimmed.</summary>
public sealed class LayoutTests
{
    [Fact]
    [Trait("Story", "US-1.1")]
    public Task Drive_card_values_fit_without_overlapping_with_many_drives() => UiThread.RunAsync(() =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        Assert.True(main.Overview.Drives.Count >= 7);
        var view = new OverviewView { DataContext = main.Overview };
        view.Measure(new Size(1190, 900));
        view.Arrange(new Rect(0, 0, 1190, 900));
        view.UpdateLayout();

        var checkedValues = 0;
        foreach (var text in Descendants<TextBlock>(view))
        {
            var path = BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path?.Path;
            if (path is not ("Free" or "Used" or "FreePercent") || text.ActualWidth <= 0)
            {
                continue;
            }

            var probe = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(probe.DesiredSize.Width <= text.ActualWidth + 0.5, $"'{text.Text}' needs {probe.DesiredSize.Width:0.0}px but has {text.ActualWidth:0.0}px");
            checkedValues++;
        }

        Assert.True(checkedValues >= 7 * 3, $"only {checkedValues} values checked");
        return Task.CompletedTask;
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in Descendants<T>(child))
            {
                yield return nested;
            }
        }
    }
}
