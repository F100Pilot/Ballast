using System.IO;
using System.Text;

using DiskDoctor.App.Services;
using DiskDoctor.App.ViewModels;

namespace DiskDoctor.App.Tests;

public sealed class CsvExportTests
{
    [Fact]
    public Task Large_files_export_writes_bom_header_and_raw_rows() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        await main.Analysis.ScanAsync(@"C:\");
        var large = main.LargeFiles;
        var path = Path.Combine(Path.GetTempPath(), $"dd-export-{Guid.NewGuid():N}.csv");
        string? suggested = null;
        try
        {
            large.SavePathPicker = name =>
            {
                suggested = name;
                return path;
            };
            Assert.True(large.ExportCsvCommand.CanExecute(null));

            large.ExportCsvCommand.Execute(null);

            Assert.StartsWith("ficheiros-grandes-", suggested, StringComparison.Ordinal);
            Assert.EndsWith(".csv", suggested, StringComparison.Ordinal);
            var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
            var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("Caminho;Tamanho (bytes);Tamanho;Última modificação;Categoria", lines[0]);
            var row = Assert.Single(lines, l => l.Contains("docker_data.vhdx", StringComparison.Ordinal));
            Assert.Contains($";{64L << 30};", row, StringComparison.Ordinal);
            Assert.Contains("Exportado", large.ExportStatus, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    });

    [Fact]
    public Task Cancelled_dialog_and_write_errors_do_not_throw() => UiThread.RunAsync(async () =>
    {
        var main = new MainViewModel(new DiskDoctorService(DemoBackend.Create()));
        await main.Analysis.ScanAsync(@"C:\");
        var large = main.LargeFiles;

        large.SavePathPicker = _ => null;
        large.ExportCsvCommand.Execute(null);
        Assert.Equal(string.Empty, large.ExportStatus);

        large.SavePathPicker = _ => Path.Combine(Path.GetTempPath(), $"dd-missing-{Guid.NewGuid():N}", "x.csv");
        large.ExportCsvCommand.Execute(null);
        Assert.StartsWith("Não foi possível", large.ExportStatus, StringComparison.Ordinal);
    });
}
