using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;
using DiskDoctor.App.Views;

namespace DiskDoctor.App.Tests;

/// <summary>
/// Renders every section with demo data to PNG (CI artifact "ui-screenshots") and fails on any WPF
/// binding error, so broken XAML is caught even though the UI cannot run on the Linux dev box.
/// </summary>
public sealed class ScreenshotTests
{
    private static readonly string[] SelectedRules = ["dev.uv.cache", "os.temp", "user.downloads.old"];

    private static string OutputDirectory =>
        Environment.GetEnvironmentVariable("DISKDOCTOR_SCREENSHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "dd-screens");

    [Fact]
    [Trait("Story", "US-10.1")]
    public Task Renders_every_section_without_binding_errors() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        await main.Analysis.ScanAsync(@"C:\");
        await main.Overview.BuildCompositionAsync();
        main.Analysis.Current = main.Analysis.Current!.Children.First(c => c.Name == "Users").Children.First(c => c.Name == "paulo");
        var shell = new ShellView { DataContext = main };

        foreach (var section in Enum.GetValues<Section>())
        {
            main.Section = section;
            Save(shell, $"{(int)section + 1:D2}-{section}");
        }

        main.Section = Section.Analysis;
        main.Analysis.ColorMode = ColorMode.Age;
        Save(shell, "02b-Analysis-by-age");
        main.Analysis.ColorMode = ColorMode.Category;
        Save(shell, "02c-Analysis-by-category");
        main.Analysis.ColorMode = ColorMode.Type;

        main.Section = Section.Cleanup;
        foreach (var id in SelectedRules)
        {
            main.Cleanup.Cards.Single(c => c.Rule.Id == id).IsSelected = true;
        }

        Save(shell, "05a-Cleanup-selected");
        await main.Cleanup.PreviewAsync();
        Save(shell, "05b-Cleanup-review");
        main.Cleanup.ToConfirmCommand.Execute(null);
        var uv = main.Cleanup.Categories.Single(c => c.Plan.Rule.Id == "dev.uv.cache");
        uv.Acknowledged = true;
        main.Cleanup.Categories.Single(c => c.Plan.Rule.Id == "os.temp").Permanent = true;
        Save(shell, "05c-Cleanup-confirm");

        Assert.Empty(UiThread.BindingErrors);
    });

    private static void Save(FrameworkElement element, string name)
    {
        const double Width = 1440;
        const double Height = 900;
        element.Measure(new Size(Width, Height));
        element.Arrange(new Rect(0, 0, Width, Height));
        element.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        element.UpdateLayout();

        var bitmap = new RenderTargetBitmap((int)(Width * 1.5), (int)(Height * 1.5), 144, 144, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new VisualBrush(element), null, new Rect(0, 0, Width, Height));
        }

        bitmap.Render(visual);
        Directory.CreateDirectory(OutputDirectory);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(OutputDirectory, name + ".png"));
        encoder.Save(stream);
    }
}
