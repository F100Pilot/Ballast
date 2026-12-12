using System.Windows.Input;

using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;

namespace DiskDoctor.App.ViewModels;

public enum Section
{
    Drives,
    Analysis,
    LargeFiles,
    Duplicates,
    Growth,
    Cleanup,
    System,
    Reports,
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private Section _section;
    private DriveMonitor? _drives;
    private DeletionWatcher? _deletions;

    public MainViewModel(DiskDoctorService service)
    {
        Service = service;
        Session = new SessionState { Suggest = service.Suggest };
        Analysis = new AnalysisViewModel(service, Session, paths => _ = CleanSelectionAsync(paths));
        Overview = new OverviewViewModel(service, Session, root =>
        {
            Analysis.Root = root;
            Section = Section.Analysis;
            if (Analysis.ScanCommand.CanExecute(null))
            {
                Analysis.ScanCommand.Execute(null);
            }
        });
        LargeFiles = new LargeFilesViewModel(service, Session, paths => _ = CleanSelectionAsync(paths));
        Duplicates = new DuplicatesViewModel(service, Session, paths => _ = CleanSelectionAsync(paths));
        Growth = new GrowthViewModel(service, Session);
        Cleanup = new CleanupViewModel(service, Session);
        System = new SystemViewModel(Session, service.SystemProbe);
        Reports = new ReportsViewModel(service, Session);
        NavigateCommand = new RelayCommand(p => { if (p is string s && Enum.TryParse<Section>(s, out var target)) { Section = target; } });
    }

    public ICommand NavigateCommand { get; }

    public DiskDoctorService Service { get; }

    public SessionState Session { get; }

    public OverviewViewModel Overview { get; }

    public AnalysisViewModel Analysis { get; }

    public LargeFilesViewModel LargeFiles { get; }

    public DuplicatesViewModel Duplicates { get; }

    public GrowthViewModel Growth { get; }

    public CleanupViewModel Cleanup { get; }

    public SystemViewModel System { get; }

    public ReportsViewModel Reports { get; }

    public string Version => "v" + DiskDoctorService.AppVersion;

    public string Footer => (Service.IsDemo ? "MODO DEMONSTRAÇÃO · dados simulados · " : string.Empty) + "Sem rede · Sem admin · Dados locais em " + Service.DataDirectory;

    public IReadOnlyList<string> RuleWarnings => Service.RuleWarnings;

    public Section Section
    {
        get => _section;
        set => Set(ref _section, value);
    }

    /// <summary>Starts live drive capacity and deletion tracking (real app only; tests drive the view models directly).</summary>
    public void StartLiveUpdates()
    {
        _drives ??= new DriveMonitor(Service.GetDrives);
        _drives.Changed += (_, drives) =>
        {
            Overview.UpdateDrives(drives);
            Analysis.UpdateDrives(drives);
        };
        _drives.Start(Service.GetDrives());

        // The demo's tree is simulated: real deletions on this PC must not touch it.
        if (!Service.IsDemo)
        {
            _deletions ??= new DeletionWatcher(Session.ApplyRemovalsAsync);
            Session.ScanCompleted += (_, _) => _deletions.Watch(Session.LastScan?.Root.FullPath);
        }
    }

    public void Dispose()
    {
        _drives?.Dispose();
        _deletions?.Dispose();
        System.Dispose();
        Duplicates.Dispose();
        Analysis.Dispose();
    }

    private async Task CleanSelectionAsync(IReadOnlyList<string> paths)
    {
        Section = Section.Cleanup;
        await Cleanup.StartManualAsync(paths).ConfigureAwait(true);
    }
}
