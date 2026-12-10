using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;

using DiskDoctor.App.Charts;
using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Suggestions;

namespace DiskDoctor.App.ViewModels;

public sealed record LegendItem(string Label, Brush Brush, string Size, string Share);

public sealed class DriveCardViewModel(DriveStatus drive, Action<DriveCardViewModel> select) : ObservableObject
{
    private bool _isSelected;

    public DriveStatus Drive { get; } = drive;

    public string Title => Drive.IsReady ? $"{Drive.Root.TrimEnd('\\')}  {Drive.Label}".Trim() : Drive.Root.TrimEnd('\\');

    public string FileSystem => Drive.IsReady ? Drive.FileSystem : "Indisponível";

    public string Total => Drive.IsReady ? ByteFormatter.Format(Drive.TotalBytes) : "—";

    public string Used => Drive.IsReady ? ByteFormatter.Format(Drive.UsedBytes) : "—";

    public string Free => Drive.IsReady ? ByteFormatter.Format(Drive.FreeBytes) : "—";

    public string FreePercent => Drive.IsReady ? ByteFormatter.FormatPercent(Drive.FreeFraction) : "—";

    public double UsedFraction => Drive.IsReady && Drive.TotalBytes > 0 ? 1 - Drive.FreeFraction : 0;

    public bool IsLow => Drive.IsLowOnSpace;

    public bool IsReady => Drive.IsReady;

    public string Status => !Drive.IsReady ? "Indisponível" : IsLow ? "Pouco espaço" : "OK";

    public string AutomationName => Drive.IsReady
        ? $"Unidade {Drive.Root}, {Used} usados de {Total}, {Free} livres ({FreePercent}). {Status}."
        : $"Unidade {Drive.Root} indisponível.";

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public ICommand SelectCommand => new RelayCommand(() => select(this));
}

/// <summary>"Discos" section (US-1.1, US-10.1).</summary>
public sealed class OverviewViewModel : ObservableObject
{
    private readonly DiskDoctorService _service;
    private readonly SessionState _session;
    private DriveCardViewModel? _selected;
    private IReadOnlyList<ChartSegment> _segments = [];
    private string _compositionNote = string.Empty;
    private string _reclaimable = "—";
    private string _reclaimableNote = "Analisa a unidade para estimar.";
    private string _growth = "—";
    private string _growthNote = string.Empty;

    public OverviewViewModel(DiskDoctorService service, SessionState session, Action<string> analyze)
    {
        _service = service;
        _session = session;
        AnalyzeCommand = new RelayCommand(() => analyze(Selected?.Drive.Root ?? @"C:\"), () => Selected?.IsReady == true);
        RefreshCommand = new RelayCommand(Refresh);
        session.ScanCompleted += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<DriveCardViewModel> Drives { get; } = [];

    public ObservableCollection<LegendItem> Legend { get; } = [];

    public ICommand AnalyzeCommand { get; }

    public ICommand RefreshCommand { get; }

    public DriveCardViewModel? Selected
    {
        get => _selected;
        private set
        {
            if (Set(ref _selected, value))
            {
                foreach (var d in Drives)
                {
                    d.IsSelected = d == value;
                }

                _ = BuildCompositionAsync();
            }
        }
    }

    public IReadOnlyList<ChartSegment> Segments
    {
        get => _segments;
        private set => Set(ref _segments, value);
    }

    public string CompositionNote
    {
        get => _compositionNote;
        private set => Set(ref _compositionNote, value);
    }

    public string Reclaimable
    {
        get => _reclaimable;
        private set => Set(ref _reclaimable, value);
    }

    public string ReclaimableNote
    {
        get => _reclaimableNote;
        private set => Set(ref _reclaimableNote, value);
    }

    public string Growth
    {
        get => _growth;
        private set => Set(ref _growth, value);
    }

    public string GrowthNote
    {
        get => _growthNote;
        private set => Set(ref _growthNote, value);
    }

    public bool AnyLowDrive => Drives.Any(d => d.IsLow);

    public string LowDriveMessage => string.Join(" ", Drives.Where(d => d.IsLow).Select(d => $"{d.Drive.Root.TrimEnd('\\')} tem só {d.FreePercent} livre."));

    public string BlockLegend { get; private set; } = string.Empty;

    public void Refresh()
    {
        var previous = Selected?.Drive.Root;
        Drives.Clear();
        foreach (var drive in _service.GetDrives().Where(d => d.Kind is DriveKind.Fixed or DriveKind.Removable or DriveKind.Optical))
        {
            Drives.Add(new DriveCardViewModel(drive, card => Selected = card));
        }

        _selected = null;
        Selected = Drives.FirstOrDefault(d => previous is not null && WinPath.AreSame(d.Drive.Root, previous))
            ?? Drives.FirstOrDefault(d => d.IsReady);
        OnPropertyChanged(nameof(AnyLowDrive));
        OnPropertyChanged(nameof(LowDriveMessage));
        UpdateKpis();
    }

    /// <summary>The breakdown walks the whole tree, so it runs off the UI thread.</summary>
    public async Task BuildCompositionAsync()
    {
        var drive = Selected?.Drive;
        if (drive is null || !drive.IsReady)
        {
            Legend.Clear();
            Segments = [];
            return;
        }

        var scan = _session.LastScan;
        IReadOnlyList<(UsageGroup Group, long Bytes)> slices = scan is not null && WinPath.AreSame(scan.Root.FullPath, drive.Root)
            ? await Task.Run(() => _service.Breakdown(scan, drive).Select(s => (s.Group, s.Bytes)).ToList()).ConfigureAwait(true)
            : [(UsageGroup.Unaccounted, drive.UsedBytes), (UsageGroup.Free, drive.FreeBytes)];
        if (Selected?.Drive != drive)
        {
            return; // selection changed meanwhile
        }

        Legend.Clear();
        CompositionNote = scan is not null && WinPath.AreSame(scan.Root.FullPath, drive.Root)
            ? "Composição da última análise. \"Não contabilizado\" inclui pontos de restauro, metadados NTFS e pastas sem acesso."
            : "Ainda sem análise desta unidade: só usado e livre.";

        var total = (double)drive.TotalBytes;
        Segments = slices
            .Select(s => new ChartSegment(Palette.GroupLabel(s.Group), s.Bytes, Palette.Group(s.Group), $"{ByteFormatter.Format(s.Bytes)} ({ByteFormatter.FormatPercent(s.Bytes / total)})"))
            .ToList();
        foreach (var s in slices.OrderByDescending(s => s.Group == UsageGroup.Free ? -1 : s.Bytes))
        {
            Legend.Add(new LegendItem(Palette.GroupLabel(s.Group), Palette.Group(s.Group), ByteFormatter.Format(s.Bytes), ByteFormatter.FormatPercent(s.Bytes / total)));
        }

        BlockLegend = $"Cada bloco ≈ {ByteFormatter.Format(drive.TotalBytes / 480)} (1/480 do volume). Representação proporcional, não a posição física dos clusters.";
        OnPropertyChanged(nameof(BlockLegend));
    }

    private void UpdateKpis()
    {
        IReadOnlyList<Suggestion> suggestions = _session.Suggestions;
        var cleanup = suggestions.Where(s => s.Kind == SuggestionKind.Cleanup).ToList();
        if (_session.LastScan is not null)
        {
            Reclaimable = ByteFormatter.Format(cleanup.Sum(s => s.EstimatedReclaimableBytes));
            var shared = cleanup.Sum(s => s.EstimatedApparentBytes - s.EstimatedReclaimableBytes);
            ReclaimableNote = shared > 0
                ? $"Em {cleanup.Count} categorias. Mais {ByteFormatter.Format(shared)} partilhados por hardlinks não seriam libertados."
                : $"Em {cleanup.Count} categorias, depois de rever cada uma.";
        }

        var history = _service.FreeSpaceHistory(Selected?.Drive.Root ?? @"C:\");
        if (history.Count >= 2)
        {
            var first = history[0];
            var last = history[^1];
            var delta = last.FreeBytes - first.FreeBytes;
            Growth = ByteFormatter.FormatSigned(delta);
            var days = Math.Max(1, (int)Math.Round((last.CapturedUtc - first.CapturedUtc).TotalDays));
            GrowthNote = $"Espaço livre nos últimos {days} dias ({history.Count} medições).";
        }
        else
        {
            Growth = "—";
            GrowthNote = "Precisa de pelo menos 2 análises guardadas.";
        }
    }
}
