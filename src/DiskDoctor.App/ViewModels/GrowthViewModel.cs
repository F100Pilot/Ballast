using System.Collections.ObjectModel;
using System.Globalization;

using DiskDoctor.App.Charts;
using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Snapshots;

namespace DiskDoctor.App.ViewModels;

public sealed record SnapshotOption(SnapshotHeader Header)
{
    public string Label => Header.FinishedUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.GetCultureInfo("pt-PT"));

    /// <summary>The ComboBox selection box falls back to ToString(); never show the record dump.</summary>
    public override string ToString() => Label;
}

public sealed record DeltaRow(string Path, string Delta, double GrowFraction, double ShrinkFraction, string Status);

public sealed record FreeSpaceRow(string Date, string Free, string Change);

public sealed record NewFileRow(string Name, string Folder, string Size);

/// <summary>"Crescimento" (US-4.2, US-4.3): what grew between snapshots and the free-space trend.</summary>
public sealed class GrowthViewModel : ObservableObject
{
    private readonly DiskDoctorService _service;
    private SnapshotOption? _older;
    private SnapshotOption? _newer;
    private IReadOnlyList<ChartPoint> _points = [];
    private string _total = "—";
    private string _drive = @"C:\";
    private bool _refreshing;

    public GrowthViewModel(DiskDoctorService service, SessionState session)
    {
        _service = service;
        session.ScanCompleted += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<SnapshotOption> Snapshots { get; } = [];

    /// <summary>Analysed roots that have snapshots (e.g. "C:\", "I:\").</summary>
    public ObservableCollection<string> Roots { get; } = [];

    public ObservableCollection<DeltaRow> Changes { get; } = [];

    public ObservableCollection<NewFileRow> NewFiles { get; } = [];

    public ObservableCollection<FreeSpaceRow> FreeSpaceTable { get; } = [];

    public IReadOnlyList<ChartPoint> FreeSpacePoints
    {
        get => _points;
        private set => Set(ref _points, value);
    }

    public string TotalDelta
    {
        get => _total;
        private set => Set(ref _total, value);
    }

    public string Drive
    {
        get => _drive;
        set
        {
            if (Set(ref _drive, value) && !_refreshing)
            {
                Refresh(keepDrive: true);
            }
        }
    }

    public string DriveLabel => Drive.TrimEnd('\\');

    public bool HasComparison => Changes.Count > 0;

    public SnapshotOption? Older
    {
        get => _older;
        set
        {
            if (Set(ref _older, value))
            {
                Compare();
            }
        }
    }

    public SnapshotOption? Newer
    {
        get => _newer;
        set
        {
            if (Set(ref _newer, value))
            {
                Compare();
            }
        }
    }

    public void Refresh(bool keepDrive = false)
    {
        _refreshing = true;
        var all = _service.ListSnapshots();
        Roots.Clear();
        foreach (var root in all.Select(h => h.Root).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            Roots.Add(root);
        }

        if (!keepDrive && all.Count > 0)
        {
            Drive = all.OrderBy(h => h.FinishedUtc).Last().Root; // most recently analysed
        }

        _refreshing = false;
        OnPropertyChanged(nameof(DriveLabel));
        Snapshots.Clear();
        foreach (var h in _service.ListSnapshots(Drive))
        {
            Snapshots.Add(new SnapshotOption(h));
        }

        _older = Snapshots.Count >= 2 ? Snapshots[0] : null;
        _newer = Snapshots.Count >= 1 ? Snapshots[^1] : null;
        OnPropertyChanged(nameof(Older));
        OnPropertyChanged(nameof(Newer));
        Compare();

        var history = _service.FreeSpaceHistory(Drive.Length >= 3 ? Drive[..3] : Drive);
        FreeSpacePoints = history.Select(s => new ChartPoint(s.CapturedUtc, s.FreeBytes)).ToList();
        FreeSpaceTable.Clear();
        for (var i = history.Count - 1; i >= 0; i--)
        {
            var change = i > 0 ? ByteFormatter.FormatSigned(history[i].FreeBytes - history[i - 1].FreeBytes) : "—";
            FreeSpaceTable.Add(new FreeSpaceRow(history[i].CapturedUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ByteFormatter.Format(history[i].FreeBytes), change));
        }
    }

    private void Compare()
    {
        Changes.Clear();
        NewFiles.Clear();
        if (Older is null || Newer is null || Older.Header.Id == Newer.Header.Id)
        {
            TotalDelta = "—";
            OnPropertyChanged(nameof(HasComparison));
            return;
        }

        var (a, b) = Older.Header.FinishedUtc <= Newer.Header.FinishedUtc ? (Older, Newer) : (Newer, Older);
        var comparison = _service.Compare(a.Header, b.Header);
        var max = comparison.TopChanges.Count == 0 ? 1 : comparison.TopChanges.Max(c => Math.Abs(c.DeltaBytes));
        foreach (var c in comparison.TopChanges)
        {
            var f = (double)Math.Abs(c.DeltaBytes) / max;
            var status = c.Kind switch { ChangeKind.New => "Nova", ChangeKind.Removed => "Removida", _ => string.Empty };
            Changes.Add(new DeltaRow(c.Path, ByteFormatter.FormatSigned(c.DeltaBytes), c.DeltaBytes > 0 ? f : 0, c.DeltaBytes < 0 ? f : 0, status));
        }

        foreach (var file in comparison.NewLargeFiles.Take(20))
        {
            NewFiles.Add(new NewFileRow(WinPath.GetName(file.Path), WinPath.GetParent(file.Path) ?? string.Empty, ByteFormatter.Format(file.SizeBytes)));
        }

        TotalDelta = ByteFormatter.FormatSigned(comparison.TotalDeltaBytes);
        OnPropertyChanged(nameof(HasComparison));
    }
}
