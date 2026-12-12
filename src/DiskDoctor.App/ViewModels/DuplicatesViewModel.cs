using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Threading;

using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Duplicates;

namespace DiskDoctor.App.ViewModels;

public sealed class DuplicateFileRow(DuplicateFile file, DuplicateGroupViewModel group) : ObservableObject
{
    private bool _isSelected;

    public string Path => file.Path;

    public string Name => WinPath.GetName(file.Path);

    public string Folder => WinPath.GetParent(file.Path) ?? string.Empty;

    public string Modified => file.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            // Anti-accident: at least one copy of every group always stays unselected.
            if (value && !_isSelected && group.Files.Count(f => !f.IsSelected) <= 1)
            {
                OnPropertyChanged();
                return;
            }

            if (Set(ref _isSelected, value))
            {
                group.Changed();
            }
        }
    }
}

public sealed class DuplicateGroupViewModel : ObservableObject
{
    private readonly Action _changed;

    public DuplicateGroupViewModel(DuplicateGroup group, Action changed)
    {
        Group = group;
        _changed = changed;
        Files = [.. group.Files.Select(f => new DuplicateFileRow(f, this))];
        SelectCopiesCommand = new RelayCommand(SelectCopies);
    }

    public DuplicateGroup Group { get; }

    public IReadOnlyList<DuplicateFileRow> Files { get; }

    public string Header => $"{Files.Count} cópias de {ByteFormatter.Format(Group.Size)}";

    public string Wasted => ByteFormatter.Format(Group.WastedBytes);

    /// <summary>Selects every copy except the oldest (first), which is kept.</summary>
    public ICommand SelectCopiesCommand { get; }

    public void Changed() => _changed();

    private void SelectCopies()
    {
        for (var i = 0; i < Files.Count; i++)
        {
            Files[i].IsSelected = i > 0;
        }
    }
}

/// <summary>"Duplicados": identical files under a chosen folder. Only reports; removal goes through the cleanup wizard.</summary>
public sealed class DuplicatesViewModel : ObservableObject, IDisposable
{
    public const int MaxGroupsShown = 300;

    private readonly DiskDoctorService _service;
    private readonly Action<IReadOnlyList<string>>? _cleanSelection;
    private readonly DispatcherTimer _progressTimer;
    private CancellationTokenSource? _cts;
    private DuplicateProgress? _progress;
    private string _root = string.Empty;
    private bool _isSearching;
    private string _status = "Escolhe uma pasta e procura. Só são comparados ficheiros com 1 MB ou mais.";

    public DuplicatesViewModel(DiskDoctorService service, SessionState session, Action<IReadOnlyList<string>>? cleanSelection = null)
    {
        _service = service;
        _cleanSelection = cleanSelection;
        _root = session.LastScan?.Root.FullPath ?? @"C:\Users";
        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _progressTimer.Tick += (_, _) => UpdateProgress();
        SearchCommand = new AsyncCommand(() => SearchAsync(Root), () => !IsSearching && _service.Duplicates is not null && Root.Length > 0, ex => Status = "Erro: " + ex.Message);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsSearching);
        PickFolderCommand = new RelayCommand(() => { if (FolderPicker() is { Length: > 0 } f) { Root = f; } }, () => !IsSearching);
        CleanSelectionCommand = new RelayCommand(() => _cleanSelection?.Invoke(SelectedPaths), () => _cleanSelection is not null && SelectedPaths.Count > 0);
        session.ScanUpdated += (_, _) => DropMissing(session);
    }

    public ObservableCollection<DuplicateGroupViewModel> Groups { get; } = [];

    public ICommand SearchCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand PickFolderCommand { get; }

    public ICommand CleanSelectionCommand { get; }

    public Func<string?> FolderPicker { get; set; } = () =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Escolher pasta para procurar duplicados" };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    };

    public string Root
    {
        get => _root;
        set => Set(ref _root, value);
    }

    public bool IsSearching
    {
        get => _isSearching;
        private set => Set(ref _isSearching, value);
    }

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public IReadOnlyList<string> SelectedPaths => Groups.SelectMany(g => g.Files).Where(f => f.IsSelected).Select(f => f.Path).ToList();

    public string CleanSelectionLabel => SelectedPaths.Count == 0 ? "Limpar seleção…" : $"Limpar seleção ({SelectedPaths.Count})…";

    public string SelectedSummary
    {
        get
        {
            var bytes = Groups.Sum(g => g.Files.Count(f => f.IsSelected) * g.Group.Size);
            return bytes == 0 ? string.Empty : $"{ByteFormatter.Format(bytes)} selecionados";
        }
    }

    public async Task SearchAsync(string root)
    {
        if (_service.Duplicates is not { } finder)
        {
            return;
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _progress = new DuplicateProgress();
        var clock = Stopwatch.StartNew();
        Groups.Clear();
        SelectionChanged();
        IsSearching = true;
        _progressTimer.Start();
        try
        {
            var progress = _progress;
            var token = _cts.Token;
            var groups = await Task.Run(() => finder.Find(root, DuplicateFinder.DefaultMinimumBytes, progress, token), token).ConfigureAwait(true);
            foreach (var g in groups.Take(MaxGroupsShown))
            {
                Groups.Add(new DuplicateGroupViewModel(g, SelectionChanged));
            }

            var wasted = groups.Sum(g => g.WastedBytes);
            Status = groups.Count == 0
                ? $"Sem duplicados em {root} ({ByteFormatter.FormatCount(progress.FilesSeen)} ficheiros, {clock.Elapsed:mm\\:ss})."
                : $"{ByteFormatter.FormatCount(groups.Count)} grupos · {ByteFormatter.Format(wasted)} em cópias a mais · {clock.Elapsed:mm\\:ss}"
                    + (groups.Count > MaxGroupsShown ? $" (a mostrar os {MaxGroupsShown} maiores)" : string.Empty)
                    + ". Mantém sempre pelo menos uma cópia de cada grupo.";
        }
        catch (OperationCanceledException)
        {
            Status = "Procura cancelada.";
        }
        finally
        {
            _progressTimer.Stop();
            IsSearching = false;
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _progressTimer.Stop();
    }

    private void UpdateProgress()
    {
        if (_progress is { } p)
        {
            Status = $"A procurar… {ByteFormatter.FormatCount(p.FilesSeen)} ficheiros vistos · {ByteFormatter.Format(p.BytesHashed)} comparados";
        }
    }

    private void SelectionChanged()
    {
        OnPropertyChanged(nameof(CleanSelectionLabel));
        OnPropertyChanged(nameof(SelectedSummary));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>After a cleanup, copies that no longer exist leave their group; groups left with one file disappear.</summary>
    private void DropMissing(SessionState session)
    {
        _ = session;
        foreach (var g in Groups.ToList())
        {
            var remaining = g.Group.Files.Where(f => _service.Exists(f.Path)).ToList();
            if (remaining.Count == g.Group.Files.Count)
            {
                continue;
            }

            var index = Groups.IndexOf(g);
            Groups.RemoveAt(index);
            if (remaining.Count > 1)
            {
                Groups.Insert(index, new DuplicateGroupViewModel(g.Group with { Files = remaining }, SelectionChanged));
            }
        }

        SelectionChanged();
    }
}
