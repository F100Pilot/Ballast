using System.Collections.ObjectModel;
using System.Windows.Media;

using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Rules;

namespace DiskDoctor.App.ViewModels;

public sealed record LargeFileRow(string Name, string Folder, string Size, string DiskShare, string Modified, string Category, string? ClassificationLabel, Brush? ClassificationBrush, string Note, double Fraction);

/// <summary>"Ficheiros grandes" (US-3.1): top 50 files ≥ 1 GiB.</summary>
public sealed class LargeFilesViewModel : ObservableObject
{
    public const long Threshold = 1L << 30;
    private readonly DiskDoctorService _service;
    private readonly SessionState _session;
    private string _summary = "Analisa uma unidade para ver os ficheiros grandes.";

    public LargeFilesViewModel(DiskDoctorService service, SessionState session)
    {
        _service = service;
        _session = session;
        session.ScanCompleted += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<LargeFileRow> Files { get; } = [];

    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    public void Refresh()
    {
        Files.Clear();
        var scan = _session.LastScan;
        if (scan is null)
        {
            return;
        }

        var files = scan.LargeFiles.Where(f => f.Size >= Threshold).Take(50).ToList();
        var max = files.Count == 0 ? 1 : files[0].Size;
        var diskTotal = _service.DriveOf(scan.Root.FullPath)?.TotalBytes ?? 0;
        foreach (var f in files)
        {
            var rule = _service.Matcher.Match(f.FullPath, isDirectory: false) ?? (WinPath.GetParent(f.FullPath) is { } dir ? _service.Matcher.MatchForTree(dir) : null);
            var note = rule?.Classification == Classification.Protected ? "Sem ação de limpeza" : f.IsSharedByHardlink ? $"{f.LinkCount} hardlinks: não liberta espaço" : string.Empty;
            Files.Add(new LargeFileRow(
                f.Name,
                WinPath.GetParent(f.FullPath) ?? string.Empty,
                ByteFormatter.Format(f.Size),
                ByteFormatter.FormatShare(f.Size, diskTotal),
                f.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                rule?.Name ?? "—",
                rule is null ? null : Palette.ClassificationLabel(rule.Classification),
                rule is null ? null : Palette.Classification(rule.Classification),
                note,
                (double)f.Size / max));
        }

        Summary = files.Count == 0
            ? "Nenhum ficheiro com mais de 1 GB."
            : $"{files.Count} ficheiros com mais de 1 GB, total {ByteFormatter.Format(files.Sum(f => f.Size))}.";
    }
}
