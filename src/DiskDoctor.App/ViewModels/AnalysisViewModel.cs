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

public sealed class TreeRowViewModel : ObservableObject
{
    private bool _isSelected;

    public event EventHandler? SelectionChanged;

    /// <summary>Full path of the folder or file; null for the aggregated "Outros" row.</summary>
    public string? FullPath { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value && FullPath is not null))
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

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

/// <summary>An analysable root in the picker: drive (with its name and free space) or a chosen folder.</summary>
public sealed class RootOption(string path, string title, string detail) : ObservableObject
{
    private string _title = title;
    private string _detail = detail;

    public string Path { get; } = path;

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    /// <summary>Free space, updated live for drives.</summary>
    public string Detail
    {
        get => _detail;
        set => Set(ref _detail, value);
    }

    public override string ToString() => Title;
}

public enum ColorMode
{
    Type,
    Age,
    Category,
}

/// <summary>"Análise" section: background scan with progress and cancel (US-2.x), navigable tree and treemap.</summary>
public sealed class AnalysisViewModel : ObservableObject, IDisposable
{
    private ColorMode _colorMode = ColorMode.Type;
    private readonly Action<IReadOnlyList<string>>? _cleanSelection;
    private readonly DiskDoctorService _service;
    private readonly SessionState _session;
    private readonly DispatcherTimer _progressTimer;
    private CancellationTokenSource? _cts;
    private ScanProgress? _progress;
    private Stopwatch? _clock;
    private string _root = @"C:\";
    private RootOption? _selectedRoot;
    private bool _isScanning;
    private string _progressText = string.Empty;
    private string _currentPath = string.Empty;
    private string _statusText = "Escolhe uma unidade ou pasta e carrega em Analisar (F5).";
    private ScanNode? _current;
    private IReadOnlyList<TreemapItem> _treemap = [];
    private string _summary = string.Empty;
    private string _hardlinkNote = string.Empty;

    public AnalysisViewModel(DiskDoctorService service, SessionState session, Action<IReadOnlyList<string>>? cleanSelection = null)
    {
        _service = service;
        _cleanSelection = cleanSelection;
        CleanSelectionCommand = new RelayCommand(() => _cleanSelection?.Invoke(SelectedPaths), () => _cleanSelection is not null && SelectedPaths.Count > 0);
        _session = session;
        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _progressTimer.Tick += (_, _) => UpdateProgress();
        ScanCommand = new AsyncCommand(() => ScanAsync(Root), () => !IsScanning, ex => StatusText = "Erro na análise: " + ex.Message);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsScanning);
        OpenCommand = new RelayCommand(p => { if (p is ScanNode n) { Current = n; } }, p => p is ScanNode);
        UpCommand = new RelayCommand(() => Current = Current?.Parent, () => Current?.Parent is not null);
        Roots = [.. service.GetDrives().Where(d => d.IsReady).Select(ToOption)];
        _selectedRoot = Roots.FirstOrDefault(r => WinPath.AreSame(r.Path, _root)) ?? Roots.FirstOrDefault();
        PickFolderCommand = new RelayCommand(PickFolder, () => !IsScanning);
        session.ScanCompleted += (_, _) => Current ??= session.LastScan?.Root;
        session.ScanUpdated += (_, _) => OnScanUpdated();
        if (session.LastScan is { } last)
        {
            Current = last.Root;
        }
    }

    public ObservableCollection<RootOption> Roots { get; }

    public ICommand PickFolderCommand { get; }

    /// <summary>Folder chooser; replaceable in tests. Returns null when cancelled.</summary>
    public Func<string?> FolderPicker { get; set; } = () =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Escolher pasta para analisar" };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    };

    public RootOption? SelectedRoot
    {
        get => _selectedRoot;
        set
        {
            if (Set(ref _selectedRoot, value) && value is not null)
            {
                Root = value.Path;
            }
        }
    }

    public ObservableCollection<TreeRowViewModel> Rows { get; } = [];

    public ObservableCollection<ScanNode> Breadcrumb { get; } = [];

    public ObservableCollection<LegendItem> Legend { get; } = [];

    public ICommand CleanSelectionCommand { get; }

    public IReadOnlyList<string> SelectedPaths => Rows.Where(r => r.IsSelected && r.FullPath is not null).Select(r => r.FullPath!).ToList();

    public string CleanSelectionLabel => SelectedPaths.Count == 0 ? "Limpar seleção…" : $"Limpar seleção ({SelectedPaths.Count})…";

    public string ColorModeHint => ColorMode switch
    {
        ColorMode.Type => "Cor = tipo de conteúdo dominante · barra = mistura de tipos",
        ColorMode.Age => "Cor = última alteração dentro da pasta",
        _ => "Cor = categoria das regras (sistema, caches, pessoais…)",
    };

    public ColorMode ColorMode
    {
        get => _colorMode;
        set
        {
            if (Set(ref _colorMode, value))
            {
                OnPropertyChanged(nameof(ColorModeHint));
                Rebuild();
            }
        }
    }

    public ICommand ScanCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand OpenCommand { get; }

    public ICommand UpCommand { get; }

    public string Root
    {
        get => _root;
        set
        {
            if (Set(ref _root, value))
            {
                // Keep the picker in sync when the root is set from elsewhere (e.g. "Analisar unidade" in Discos).
                var match = Roots.FirstOrDefault(r => WinPath.AreSame(r.Path, value));
                if (match is not null && !ReferenceEquals(match, _selectedRoot))
                {
                    _selectedRoot = match;
                    OnPropertyChanged(nameof(SelectedRoot));
                }
            }
        }
    }

    /// <summary>Live drive reading: refreshes names and free space in place; adds new drives, drops removed ones (never the selected one).</summary>
    public void UpdateDrives(IReadOnlyList<DiskDoctor.Domain.FileSystem.DriveStatus> drives)
    {
        var ready = drives.Where(d => d.IsReady).ToList();
        foreach (var d in ready)
        {
            var option = Roots.FirstOrDefault(r => WinPath.AreSame(r.Path, d.Root));
            if (option is null)
            {
                Roots.Add(ToOption(d));
            }
            else
            {
                option.Title = TitleOf(d);
                option.Detail = DetailOf(d);
            }
        }

        foreach (var gone in Roots.Where(r => WinPath.IsRoot(r.Path) && !ready.Any(d => WinPath.AreSame(d.Root, r.Path)) && !ReferenceEquals(r, _selectedRoot)).ToList())
        {
            Roots.Remove(gone);
        }
    }

    private static RootOption ToOption(DiskDoctor.Domain.FileSystem.DriveStatus d) => new(d.Root, TitleOf(d), DetailOf(d));

    private static string TitleOf(DiskDoctor.Domain.FileSystem.DriveStatus d)
    {
        var letter = d.Root.TrimEnd('\\');
        return string.IsNullOrWhiteSpace(d.Label) ? letter : $"{letter}  {d.Label}";
    }

    private static string DetailOf(DiskDoctor.Domain.FileSystem.DriveStatus d) =>
        $"{ByteFormatter.Format(d.FreeBytes)} livres de {ByteFormatter.Format(d.TotalBytes)}";

    private void PickFolder()
    {
        var folder = FolderPicker();
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        var option = Roots.FirstOrDefault(r => WinPath.AreSame(r.Path, folder))
            ?? new RootOption(folder, WinPath.GetName(folder), folder);
        if (!Roots.Contains(option))
        {
            Roots.Add(option);
        }

        SelectedRoot = option;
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
            var scanTime = _clock.Elapsed;
            UpdateProgress();
            var metrics = _service.RecordMetrics(result, _progress, scanTime);
            if (!result.IsComplete)
            {
                StatusText = "Análise cancelada. Os resultados parciais não foram guardados.";
                return;
            }

            var suggestions = await Task.Run(() => _service.Suggest(result)).ConfigureAwait(true);
            await Task.Run(() => _service.SaveSnapshot(result)).ConfigureAwait(true);
            _session.Publish(result, suggestions);
            Current = result.Root;
            StatusText = $"Concluída: {metrics.Summary}. Snapshot guardado.";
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

    /// <summary>Deleted items leave the view; if the open folder itself is gone, go up to the nearest one that still exists.</summary>
    private void OnScanUpdated()
    {
        var scan = _session.LastScan;
        var node = Current;
        while (node is not null && scan is not null && !ReferenceEquals(scan.Find(node.FullPath), node))
        {
            node = node.Parent;
        }

        if (!ReferenceEquals(node, Current))
        {
            Current = node ?? scan?.Root;
            return;
        }

        Rebuild();
        OnPropertyChanged(nameof(CurrentSize));
        OnPropertyChanged(nameof(CleanSelectionLabel));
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
        var now = _service.Time.GetUtcNow().UtcDateTime;
        var legendBytes = new Dictionary<string, (Brush Brush, long Bytes)>();

        void Count(string label, Brush brush, long bytes)
        {
            legendBytes[label] = legendBytes.TryGetValue(label, out var e) ? (e.Brush, e.Bytes + bytes) : (brush, bytes);
        }

        (Brush Brush, string Label) Paint(UsageGroup group, ContentKind kind, DateTime lastWrite) => ColorMode switch
        {
            ColorMode.Type => (Palette.Kind(kind), Palette.KindLabel(kind)),
            ColorMode.Age => Palette.Age(lastWrite, now) is var a ? (a.Brush, a.Label) : default,
            _ => (Palette.Group(group), Palette.GroupLabel(group)),
        };

        IReadOnlyList<(Brush, double)> MixOf(IReadOnlyList<long> kinds)
        {
            var sum = kinds.Sum();
            return ColorMode != ColorMode.Type || sum <= 0
                ? []
                : kinds.Select((b, k) => (Palette.Kind((ContentKind)k), (double)b / sum)).Where(m => m.Item2 > 0.01).OrderByDescending(m => m.Item2).ToList();
        }

        foreach (var child in node.Children.Take(50))
        {
            var rule = _service.Matcher.MatchForTree(child.FullPath);
            var group = rule?.Group ?? GroupFor(child.FullPath);
            var paint = Paint(group, child.DominantKind, child.LastWriteUtc);
            Count(paint.Label, paint.Brush, child.ApparentBytes);
            Rows.Add(new TreeRowViewModel
            {
                FullPath = child.FullPath,
                Name = child.Name,
                Size = ByteFormatter.Format(child.ApparentBytes),
                Share = ByteFormatter.FormatShare(child.ApparentBytes, node.ApparentBytes),
                Reclaimable = ByteFormatter.Format(child.ReclaimableBytes),
                Files = ByteFormatter.FormatCount(child.FileCount),
                Modified = child.LastWriteUtc == DateTime.MinValue ? "—" : child.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                Fraction = (double)child.ReclaimableBytes / total,
                SharedFraction = (double)Math.Max(0, child.ApparentBytes - child.ReclaimableBytes) / total,
                GroupBrush = paint.Brush,
                ClassificationLabel = rule is null ? null : Palette.ClassificationLabel(rule.Classification),
                ClassificationBrush = rule is null ? null : Palette.Classification(rule.Classification),
                IsFolder = true,
                Node = child,
                Note = child.IsAccessDenied ? "Acesso negado" : string.Empty,
            });
            items.Add(new TreemapItem(child.Name, child.ApparentBytes, paint.Brush, $"{ByteFormatter.Format(child.ApparentBytes)} · {ByteFormatter.FormatShare(child.ApparentBytes, node.ApparentBytes)} · {paint.Label}", child)
            {
                Mix = MixOf(child.KindBytes),
            });
        }

        foreach (var file in node.TopFiles.Take(20))
        {
            var rule = _service.Matcher.Match(file.FullPath, isDirectory: false);
            var filePaint = Paint(rule?.Group ?? GroupFor(file.FullPath), ContentKinds.Classify(file.Name), file.LastWriteUtc);
            Count(filePaint.Label, filePaint.Brush, file.Size);
            Rows.Add(new TreeRowViewModel
            {
                FullPath = file.FullPath,
                Name = file.Name,
                Size = ByteFormatter.Format(file.Size),
                Share = ByteFormatter.FormatShare(file.Size, node.ApparentBytes),
                Reclaimable = file.LinkCount == 1 ? ByteFormatter.Format(file.Size) : ByteFormatter.Format(0),
                Files = "—",
                Modified = file.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                Fraction = file.LinkCount == 1 ? (double)file.Size / total : 0,
                SharedFraction = file.LinkCount == 1 ? 0 : (double)file.Size / total,
                GroupBrush = filePaint.Brush,
                ClassificationLabel = rule is null ? null : Palette.ClassificationLabel(rule.Classification),
                ClassificationBrush = rule is null ? null : Palette.Classification(rule.Classification),
                Note = file.IsSharedByHardlink ? $"{file.LinkCount} hardlinks" : string.Empty,
            });
            if (file.Size > total / 200)
            {
                items.Add(new TreemapItem(file.Name, file.Size, filePaint.Brush, $"{ByteFormatter.Format(file.Size)} · {ByteFormatter.FormatShare(file.Size, node.ApparentBytes)} · {filePaint.Label}", null));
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
        Legend.Clear();
        foreach (var (label, (brush, bytes)) in legendBytes.OrderByDescending(kv => kv.Value.Bytes))
        {
            Legend.Add(new LegendItem(label, brush, ByteFormatter.Format(bytes), ByteFormatter.FormatShare(bytes, total)));
        }

        foreach (var row in Rows)
        {
            row.SelectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(CleanSelectionLabel));
                CommandManager.InvalidateRequerySuggested();
            };
        }

        OnPropertyChanged(nameof(CleanSelectionLabel));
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
