using System.Windows.Input;

using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;

namespace DiskDoctor.App.ViewModels;

public enum Section
{
    Drives,
    Analysis,
    LargeFiles,
    Growth,
    Cleanup,
    System,
    Reports,
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private Section _section;

    public MainViewModel(DiskDoctorService service)
    {
        Service = service;
        Session = new SessionState();
        Analysis = new AnalysisViewModel(service, Session);
        Overview = new OverviewViewModel(service, Session, root =>
        {
            Analysis.Root = root;
            Section = Section.Analysis;
            if (Analysis.ScanCommand.CanExecute(null))
            {
                Analysis.ScanCommand.Execute(null);
            }
        });
        LargeFiles = new LargeFilesViewModel(service, Session);
        Growth = new GrowthViewModel(service, Session);
        Cleanup = new CleanupViewModel(service, Session);
        System = new SystemViewModel(Session);
        Reports = new ReportsViewModel(service, Session);
        NavigateCommand = new RelayCommand(p => { if (p is string s && Enum.TryParse<Section>(s, out var target)) { Section = target; } });
    }

    public ICommand NavigateCommand { get; }

    public DiskDoctorService Service { get; }

    public SessionState Session { get; }

    public OverviewViewModel Overview { get; }

    public AnalysisViewModel Analysis { get; }

    public LargeFilesViewModel LargeFiles { get; }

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

    public void Dispose() => Analysis.Dispose();
}
