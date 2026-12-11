using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;
using DiskDoctor.App.Views;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.App.Tests;

/// <summary>Drive figures follow the disk live, and deleted items disappear from every section without a rescan.</summary>
public sealed class LiveUpdateTests
{
    private const long GB = 1024L * 1024 * 1024;

    [Fact]
    [Trait("Story", "US-1.1")]
    public Task Drive_capacity_updates_in_place_on_every_reading() => UiThread.RunAsync(() =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        var drives = main.Service.GetDrives().ToList();
        var card = main.Overview.Drives.Single(d => d.Drive.Root == @"D:\");
        card.SelectCommand.Execute(null);
        var option = main.Analysis.Roots.Single(r => r.Path == @"D:\");
        var changed = new List<string?>();
        card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        var d = drives.Single(x => x.Root == @"D:\");
        drives[drives.IndexOf(d)] = d with { FreeBytes = 100 * GB };
        main.Overview.UpdateDrives(drives);
        main.Analysis.UpdateDrives(drives);

        Assert.Same(card, main.Overview.Drives.Single(x => x.Drive.Root == @"D:\")); // same card: no flicker
        Assert.True(card.IsSelected);
        Assert.Equal(ByteFormatter(100 * GB), card.Free);
        Assert.NotEmpty(changed);
        Assert.StartsWith(ByteFormatter(100 * GB), option.Detail, StringComparison.Ordinal);

        drives.Add(new DriveStatus(@"G:\", "Pen", "exFAT", DriveKind.Removable, true, 64 * GB, 60 * GB));
        main.Overview.UpdateDrives(drives);
        main.Analysis.UpdateDrives(drives);
        Assert.Contains(main.Overview.Drives, x => x.Drive.Root == @"G:\");
        Assert.Contains(main.Analysis.Roots, r => r.Title == "G:  Pen");
        Assert.True(main.Overview.Drives.Single(x => x.Drive.Root == @"D:\").IsSelected); // selection survives a new drive

        drives.RemoveAt(drives.Count - 1);
        main.Analysis.UpdateDrives(drives);
        Assert.DoesNotContain(main.Analysis.Roots, r => r.Path == @"G:\");
        return Task.CompletedTask;
    });

    [Fact]
    [Trait("Story", "US-6.1")]
    public Task Deleted_file_disappears_from_every_section() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        await main.Analysis.ScanAsync(@"C:\");
        var victim = main.LargeFiles.Files.First(f => f.Name == "docker_data.vhdx").FullPath;
        var folder = Path.GetDirectoryName(victim)!;
        var before = main.Session.LastScan!.Root.ApparentBytes;
        var updated = 0;
        main.Session.ScanUpdated += (_, _) => updated++;

        Assert.True(await main.Session.ApplyRemovalsAsync([new RemovedPath(victim)]));

        Assert.Equal(1, updated);
        Assert.DoesNotContain(main.LargeFiles.Files, f => f.FullPath == victim);
        Assert.Equal(before - (64 * GB), main.Session.LastScan!.Root.ApparentBytes);
        Assert.DoesNotContain(main.Session.LastScan.Find(folder)!.TopFiles, f => f.Name == "docker_data.vhdx");

        // The open folder is deleted: the analysis goes up to the nearest folder that still exists.
        main.Analysis.Current = main.Session.LastScan.Find(folder);
        await main.Session.ApplyRemovalsAsync([new RemovedPath(folder)]);
        Assert.NotNull(main.Analysis.Current);
        Assert.Null(main.Session.LastScan.Find(folder));
        Assert.DoesNotContain(main.Analysis.Rows, r => r.FullPath == folder);
    });

    [Fact]
    public Task Watcher_reports_deletions_made_by_other_programs() => UiThread.RunAsync(async () =>
    {
        var root = Directory.CreateTempSubdirectory("dd-watch-").FullName;
        try
        {
            var file = Path.Combine(root, "old.bin");
            await File.WriteAllBytesAsync(file, new byte[16], TestContext.Current.CancellationToken);
            var removed = new List<RemovedPath>();
            using var watcher = new DeletionWatcher(batch =>
            {
                removed.AddRange(batch);
                return Task.CompletedTask;
            });
            watcher.Watch(root);

            File.Delete(file); // as Explorer or a shell would
            for (var i = 0; i < 50 && removed.Count == 0; i++)
            {
                await Task.Delay(100, TestContext.Current.CancellationToken);
                await watcher.FlushAsync();
            }

            Assert.Contains(removed, r => string.Equals(r.Path, file, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    });

    [Fact]
    [Trait("Story", "US-10.1")]
    public Task No_text_is_left_in_the_default_black_on_the_dark_background() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        await main.Analysis.ScanAsync(@"C:\");
        await main.Analysis.ScanAsync(@"C:\"); // two snapshots: "Onde o espaço mudou" has rows
        var shell = new ShellView { DataContext = main };
        var offenders = new List<string>();

        foreach (var section in Enum.GetValues<Section>())
        {
            main.Section = section;
            shell.Measure(new Size(1440, 900));
            shell.Arrange(new Rect(0, 0, 1440, 900));
            shell.UpdateLayout();
            foreach (var text in Descendants<TextBlock>(shell))
            {
                if (!string.IsNullOrWhiteSpace(text.Text) && text.IsVisible && text.Foreground is SolidColorBrush { Color: var c }
                    && c.A > 0 && c.R < 0x30 && c.G < 0x30 && c.B < 0x30 && !InsideButton(text))
                {
                    offenders.Add($"{section}: '{text.Text}'");
                }

                if (text.Text.Contains(" { ", StringComparison.Ordinal))
                {
                    offenders.Add($"{section}: record dump '{text.Text}'");
                }
            }
        }

        Assert.Empty(offenders);
    });

    private static string ByteFormatter(long bytes) => Domain.Common.ByteFormatter.Format(bytes);

    private static bool InsideButton(DependencyObject element)
    {
        for (var e = VisualTreeHelper.GetParent(element); e is not null; e = VisualTreeHelper.GetParent(e))
        {
            if (e is Button)
            {
                return true; // accent buttons use dark text on orange by design
            }
        }

        return false;
    }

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
