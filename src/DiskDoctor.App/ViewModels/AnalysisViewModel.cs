using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using DiskDoctor.App.Charts;
using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.App.ViewModels;

public sealed class TreeRowViewModel
{
    public required string Name { get; init; }

    public required string Size { get; init; }

    /// <summary>Share of the current folder ("% do pai").</summary>
    public required string Share { get; init; }

    public required string Reclaimable { get; init; }

    public required string Files { get; init; }

    public required string Modified { get; init; }

    public required double Fraction { get; init; }

    public required double SharedFraction { get; init; }

    public required Brush GroupBrush { get; init; }

    public string? ClassificationLabel { get; init; }

    public Brush? ClassificationBrush { get; init; }

    public bool IsFolder { get; init; }

    public bool IsAggregate { get; init; }

    public ScanNode? Node { get; init; }

    public string Note { get; init; } = string.Empty;
}

/// <summary>"Análise" section: background scan with progress and cancel (US-2.x), navigable tree and treemap.</summary>
public sealed class AnalysisViewModel : ObservableObject, IDisposable
{
    private readonly DiskDoctorService _service;
    private readonly SessionState _session;
    private readonly DispatcherTimer _progressTimer;
    private CancellationTokenSource? _cts;
    private ScanProgress? _progress;
    private Stopwatch? _clock;
    private string _root = @"C:\";
    private bool _isScanning;
    private string _progressText = string.Empty;
    private string _currentPath = string.Empty;
    private string _statusText = "Escolhe uma unidade ou pasta e carrega em Analisar (F5).";
    private ScanNode? _current;
    private IReadOnlyList<TreemapItem> _treemap = [];
    private string _summary = string.Empty;
    private string _hardlinkNote = string.Empty;

    public AnalysisViewModel(DiskDoctorService service, SessionState session)
    {
        _service = service;
        _session = session;
        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _progressTimer.Tick += (_, _) => UpdateProgress();
        ScanCommand = new AsyncCommand(() => ScanAsync(Root), () => !IsScanning, ex => StatusText = "Erro na análise: " + ex.Message);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsScanning);
        OpenCommand = new RelayCommand(p => { if (p is ScanNode n) { Current = n; } }, p => p is ScanNode);
        UpCommand = new RelayCommand(() => Current = Current?.Parent, () => Current?.Parent is not null);
        Roots = [.. service.GetDrives().Where(d => d.IsReady).Select(d => d.Root)];
        session.ScanCompleted += (_, _) => Current ??= session.LastScan?.Root;
        if (session.LastScan is { } last)
        {
            Current = last.Root;
        }
    }

    public ObservableCollection<string> Roots { get; }

    public ObservableCollection<TreeRowViewModel> Rows { get; } = [];

    public ObservableCollection<ScanNode> Breadcrumb { get; } = [];

    public ICommand ScanCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand OpenCommand { get; }

    public ICommand UpCommand { get; }

    public string Root
    {
        get => _root;
        set => Set(ref _root, value);
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (Set(ref _isScanning, value))
            {
                OnPropertyChanged(nameof(HasResult));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool HasResult => !IsScanning && Current is not null;

    public string ProgressText
    {
        get => _progressText;
        private set => Set(ref _progressText, value);
    }

    public string CurrentPath
    {
        get => _currentPath;
        private set => Set(ref _currentPath, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    public string HardlinkNote
    {
        get => _hardlinkNote;
        private set => Set(ref _hardlinkNote, value);
    }

    public IReadOnlyList<TreemapItem> Treemap
    {
        get => _treemap;
        private set => Set(ref _treemap, value);
    }

    public ScanNode? Current
    {
        get => _current;
        set
        {
            if (Set(ref _current, value))
            {
                Rebuild();
                OnPropertyChanged(nameof(HasResult));
                OnPropertyChanged(nameof(CurrentTitle));
                OnPropertyChanged(nameof(CurrentSize));
            }
        }
    }

    public string CurrentTitle => Current?.FullPath ?? string.Empty;

    public string CurrentSize
    {
        get
        {
            if (Current is null)
            {
                return string.Empty;
            }

            var drive = _service.DriveOf(Current.FullPath);
            var ofDisk = drive is null ? string.Empty : $" · {ByteFormatter.FormatShare(Current.ApparentBytes, drive.TotalBytes)} de {drive.Root.TrimEnd('\\')}";
            return $"{ByteFormatter.Format(Current.ApparentBytes)}{ofDisk} · recuperável {ByteFormatter.Format(Current.ReclaimableBytes)} · {ByteFormatter.FormatCount(Current.FileCount)} ficheiros";
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _progressTimer.Stop();
    }

    public async Task ScanAsync(string root)
    {
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _progress = new ScanProgress();
        _clock = Stopwatch.StartNew();
        IsScanning = true;
        StatusText = string.Empty;
        _progressTimer.Start();
        try
        {
            var result = await Task.Run(() => _service.ScanAsync(root, _progress, _cts.Token)).ConfigureAwait(true);
            UpdateProgress();
            if (!result.IsComplete)
            {
                StatusText = "Análise cancelada. Os resultados parciais não foram guardados.";
                return;
            }

            var suggestions = await Task.Run(() => _service.Suggest(result)).ConfigureAwait(true);
            await Task.Run(() => _service.SaveSnapshot(result)).ConfigureAwait(true);
            _session.Publish(result, suggestions);
            Current = result.Root;
            StatusText = $"Concluída em {_clock.Elapsed:mm\\:ss}. Snapshot guardado.";
        }
        finally
        {
            _progressTimer.Stop();
            IsScanning = false;
        }
    }

    private void UpdateProgress()
    {
        if (_progress is null || _clock is null)
        {
            return;
        }

        ProgressText = $"{ByteFormatter.FormatCount(_progress.FilesScanned)} ficheiros · {ByteFormatter.Format(_progress.BytesScanned)} · {_clock.Elapsed:mm\\:ss}";
        CurrentPath = _progress.CurrentPath;
    }

    private void Rebuild()
    {
        Rows.Clear();
        Breadcrumb.Clear();
        var node = Current;
        if (node is null)
        {
            Treemap = [];
            return;
        }

        for (var n = node; n is not null; n = n.Parent)
        {
            Breadcrumb.Insert(0, n);
        }

        var total = Math.Max(1, node.ApparentBytes);
        var items = new List<TreemapItem>();
        foreach (var child in node.Children.Take(50))
        {
            var rule = _service.Matcher.MatchForTree(child.FullPath);
            var group = rule?.Group ?? GroupFor(child.FullPath);
            Rows.Add(new TreeRowViewModel
            {
                Name = child.Name,
                Size = ByteFormatter.Format(child.ApparentBytes),
                Share = ByteFormatter.FormatShare(child.ApparentBytes, node.ApparentBytes),
                Reclaimable = ByteFormatter.Format(child.ReclaimableBytes),
                Files = ByteFormatter.FormatCount(child.FileCount),
                Modified = child.LastWriteUtc == DateTime.MinValue ? "—" : child.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                Fraction = (double)child.ReclaimableBytes / total,
                SharedFraction = (double)Math.Max(0, child.ApparentBytes - child.ReclaimableBytes) / total,
                GroupBrush = Palette.Group(group),
                ClassificationLabel = rule is null ? null : Palette.ClassificationLabel(rule.Classification),
                ClassificationBrush = rule is null ? null : Palette.Classification(rule.Classification),
                IsFolder = true,
                Node = child,
                Note = child.IsAccessDenied ? "Acesso negado" : string.Empty,
            });
            items.Add(new TreemapItem(child.Name, child.ApparentBytes, Palette.Group(group), $"{ByteFormatter.Format(child.ApparentBytes)} · {ByteFormatter.FormatShare(child.ApparentBytes, node.ApparentBytes)}", child));
        }

        foreach (var file in node.TopFiles.Take(20))
        {
            var rule = _service.Matcher.Match(file.FullPath, isDirectory: false);
            Rows.Add(new TreeRowViewModel
            {
                Name = file.Name,
                Size = ByteFormatter.Format(file.Size),
                Share = ByteFormatter.FormatShare(file.Size, node.ApparentBytes),
                Reclaimable = file.LinkCount == 1 ? ByteFormatter.Format(file.Size) : ByteFormatter.Format(0),
                Files = "—",
                Modified = file.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                Fraction = file.LinkCount == 1 ? (double)file.Size / total : 0,
                SharedFraction = file.LinkCount == 1 ? 0 : (double)file.Size / total,
                GroupBrush = Palette.Group(rule?.Group ?? GroupFor(file.FullPath)),
                ClassificationLabel = rule is null ? null : Palette.ClassificationLabel(rule.Classification),
                ClassificationBrush = rule is null ? null : Palette.Classification(rule.Classification),
                Note = file.IsSharedByHardlink ? $"{file.LinkCount} hardlinks" : string.Empty,
            });
            if (file.Size > total / 200)
            {
                items.Add(new TreemapItem(file.Name, file.Size, Palette.Group(rule?.Group ?? GroupFor(file.FullPath)), $"{ByteFormatter.Format(file.Size)} · {ByteFormatter.FormatShare(file.Size, node.ApparentBytes)}", null));
            }
        }

        var others = node.OtherFilesBytes + node.Children.Skip(50).Sum(c => c.ApparentBytes) + node.TopFiles.Skip(20).Sum(f => f.Size);
        if (others > 0)
        {
            Rows.Add(new TreeRowViewModel
            {
                Name = $"Outros ({ByteFormatter.FormatCount(node.OtherFilesCount + Math.Max(0, node.Children.Count - 50) + Math.Max(0, node.TopFiles.Count - 20))} itens)",
                Size = ByteFormatter.Format(others),
                Share = ByteFormatter.FormatShare(others, node.ApparentBytes),
                Reclaimable = "—",
                Files = "—",
                Modified = string.Empty,
                Fraction = (double)others / total,
                SharedFraction = 0,
                GroupBrush = Palette.Neutral,
                IsAggregate = true,
            });
        }

        Treemap = items;
        var parts = new List<string>();
        if (node.CloudOnlySkipped > 0)
        {
            parts.Add($"{ByteFormatter.FormatCount(node.CloudOnlySkipped)} ficheiros só na cloud ignorados");
        }

        if (node.LinksSkipped > 0)
        {
            parts.Add($"{ByteFormatter.FormatCount(node.LinksSkipped)} junctions/symlinks não seguidos");
        }

        if (node.AccessDeniedCount > 0)
        {
            parts.Add($"{ByteFormatter.FormatCount(node.AccessDeniedCount)} pastas sem acesso");
        }

        Summary = parts.Count == 0 ? string.Empty : string.Join(" · ", parts);
        var shared = node.ApparentBytes - node.ReclaimableBytes;
        HardlinkNote = shared > node.ApparentBytes / 20
            ? $"{ByteFormatter.Format(shared)} nesta pasta estão partilhados por hardlinks ou não verificáveis: apagar não liberta esse espaço."
            : string.Empty;
    }

    private UsageGroup GroupFor(string path)
    {
        var profile = WinPath.Normalize(_service.Environment.GetVariable("USERPROFILE"));
        var users = profile is null ? null : WinPath.GetParent(profile);
        return users is not null && WinPath.IsSameOrUnder(path, users) ? UsageGroup.Personal : UsageGroup.Other;
    }
}
