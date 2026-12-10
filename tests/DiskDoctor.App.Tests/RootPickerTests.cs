using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;

namespace DiskDoctor.App.Tests;

public sealed class RootPickerTests
{
    [Fact]
    public Task Drive_picker_shows_names_and_free_space_and_folder_choice_becomes_the_root() => UiThread.RunAsync(() =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        var analysis = main.Analysis;

        var c = Assert.Single(analysis.Roots, r => r.Path == @"C:\");
        Assert.Equal("C:  Windows", c.Title);
        Assert.Contains("livres de", c.Detail, StringComparison.Ordinal);
        Assert.Contains(analysis.Roots, r => r.Title == "E:  MSFS2024");
        Assert.DoesNotContain(analysis.Roots, r => r.Path == @"Z:\"); // not ready

        analysis.FolderPicker = () => @"I:\Software";
        analysis.PickFolderCommand.Execute(null);

        Assert.Equal(@"I:\Software", analysis.Root);
        Assert.Equal("Software", analysis.SelectedRoot!.Title);

        analysis.Root = @"D:\"; // set from elsewhere (Discos) keeps the picker in sync
        Assert.Equal(@"D:\", analysis.SelectedRoot!.Path);
        return Task.CompletedTask;
    });
}
