using System.Collections.ObjectModel;
using System.Windows.Media;

using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Reporting;
using DiskDoctor.Domain.Rules;

namespace DiskDoctor.App.ViewModels;

public sealed record LargeFileRow(string FullPath, string Name, string Folder, string Size, string DiskShare, string Modified, string Category, string? ClassificationLabel, Brush? ClassificationBrush, string Note, double Fraction)
{
    public SelectableFlag Selection { get; } = new();

    /// <summary>Raw size for export (the <c>Size</c> column holds the formatted text).</summary>
    public long Bytes { get; init; }

    public DateTime ModifiedUtc { get; init; }
}

/// <summary>Mutable selection flag for an otherwise immutable row.</summary>
public sealed class SelectableFlag : DiskDoctor.App.Mvvm.ObservableObject
{
    private bool _isSelected;

    public event EventHandler? Changed;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}

/// <summary>"Ficheiros grandes" (US-3.1): top 50 files ≥ 1 GiB.</summary>
public sealed class LargeFilesViewModel : ObservableObject
{
    public const long Threshold = 1L << 30;
    private readonly DiskDoctorService _service;
    private readonly SessionState _session;
    private string _summary = "Analisa uma unidade para ver os ficheiros grandes.";

    private string _exportStatus = string.Empty;
    private readonly Action<IReadOnlyList<string>>? _cleanSelection;

    public LargeFilesViewModel(DiskDoctorService service, SessionState session, Action<IReadOnlyList<string>>? cleanSelection = null)
    {
        _service = service;
        _cleanSelection = cleanSelection;
        CleanSelectionCommand = new DiskDoctor.App.Mvvm.RelayCommand(() => _cleanSelection?.Invoke(SelectedPaths), () => _cleanSelection is not null && SelectedPaths.Count > 0);
        _session = session;
        ExportCsvCommand = new DiskDoctor.App.Mvvm.RelayCommand(ExportCsv, () => Files.Count > 0);
        session.ScanCompleted += (_, _) => Refresh();
        session.ScanUpdated += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<LargeFileRow> Files { get; } = [];

    public System.Windows.Input.ICommand CleanSelectionCommand { get; }

    public System.Windows.Input.ICommand ExportCsvCommand { get; }

    /// <summary>Save dialog (takes a suggested file name); replaceable in tests. Returns null when cancelled.</summary>
    public Func<string, string?> SavePathPicker { get; set; } = CsvExporter.ShowSaveDialog;

    public string ExportStatus
    {
        get => _exportStatus;
        private set => Set(ref _exportStatus, value);
    }

    public IReadOnlyList<string> SelectedPaths => Files.Where(f => f.Selection.IsSelected).Select(f => f.FullPath).ToList();

    public string CleanSelectionLabel => SelectedPaths.Count == 0 ? "Limpar seleção…" : $"Limpar seleção ({SelectedPaths.Count})…";

    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    private void ExportCsv()
    {
        var rows = Files.Select(f => (IReadOnlyList<CsvField>)
        [
            CsvField.Text(f.FullPath),
            CsvField.Number(f.Bytes),
            CsvField.Text(f.Size),
            CsvField.Text(f.ModifiedUtc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
            CsvField.Text(f.Category),
        ]).ToList();
        var status = CsvExporter.Export(SavePathPicker, CsvExporter.SuggestedName("ficheiros-grandes"), ["Caminho", "Tamanho (bytes)", "Tamanho", "Última modificação", "Categoria"], rows);
        if (status is not null)
        {
            ExportStatus = status;
        }
    }

    public void Refresh()
    {
        Files.Clear();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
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
            var row = new LargeFileRow(
                f.FullPath,
                f.Name,
                WinPath.GetParent(f.FullPath) ?? string.Empty,
                ByteFormatter.Format(f.Size),
                ByteFormatter.FormatShare(f.Size, diskTotal),
                f.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                rule?.Name ?? "—",
                rule is null ? null : Palette.ClassificationLabel(rule.Classification),
                rule is null ? null : Palette.Classification(rule.Classification),
                note,
                (double)f.Size / max)
            {
                Bytes = f.Size,
                ModifiedUtc = f.LastWriteUtc,
            };
            row.Selection.Changed += (_, _) =>
            {
                OnPropertyChanged(nameof(CleanSelectionLabel));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            };
            Files.Add(row);
        }

        Summary = files.Count == 0
            ? "Nenhum ficheiro com mais de 1 GB."
            : $"{files.Count} ficheiros com mais de 1 GB, total {ByteFormatter.Format(files.Sum(f => f.Size))}.";
    }
}
