using System.Diagnostics;
using System.Windows.Input;

using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;
using DiskDoctor.Domain.Snapshots;

namespace DiskDoctor.App.ViewModels;

/// <summary>"Relatórios" (US-9.1) and weekly scheduled scan (US-4.4).</summary>
public sealed class ReportsViewModel : ObservableObject
{
    private readonly DiskDoctorService _service;
    private readonly SessionState _session;
    private string _exportStatus = string.Empty;
    private string _scheduleStatus = string.Empty;
    private string? _lastHtml;

    public ReportsViewModel(DiskDoctorService service, SessionState session)
    {
        _service = service;
        _session = session;
        ExportCommand = new RelayCommand(Export);
        OpenReportCommand = new RelayCommand(() => Open(_lastHtml!), () => _lastHtml is not null && !_service.IsDemo);
        ToggleScheduleCommand = new RelayCommand(ToggleSchedule);
        OpenLogsCommand = new RelayCommand(() => Open(_service.LogDirectory), () => !_service.IsDemo);
        UpdateScheduleStatus();
    }

    public ICommand ExportCommand { get; }

    public ICommand OpenReportCommand { get; }

    public ICommand ToggleScheduleCommand { get; }

    public ICommand OpenLogsCommand { get; }

    public string DataDirectory => _service.DataDirectory;

    public string LogDirectory => _service.LogDirectory;

    public bool IsScheduled => _service.Scheduler.IsEnabled;

    public string ScheduleButton => IsScheduled ? "Desativar análise semanal" : "Ativar análise semanal";

    public string ExportStatus
    {
        get => _exportStatus;
        private set => Set(ref _exportStatus, value);
    }

    public string ScheduleStatus
    {
        get => _scheduleStatus;
        private set => Set(ref _scheduleStatus, value);
    }

    private void Export()
    {
        SnapshotComparison? comparison = null;
        var snapshots = _service.ListSnapshots(@"C:\");
        if (snapshots.Count >= 2)
        {
            comparison = _service.Compare(snapshots[0], snapshots[^1]);
        }

        var (html, text) = _service.ExportReport(_session.LastScan, comparison, _session.Suggestions);
        _lastHtml = html;
        ExportStatus = $"Relatório guardado:\n{html}\n{text}";
        CommandManager.InvalidateRequerySuggested();
    }

    private void ToggleSchedule()
    {
        var error = IsScheduled ? _service.Scheduler.Disable() : _service.Scheduler.Enable(@"C:\", DayOfWeek.Sunday, new TimeOnly(10, 0));
        UpdateScheduleStatus(error);
    }

    private void UpdateScheduleStatus(string? error = null)
    {
        OnPropertyChanged(nameof(IsScheduled));
        OnPropertyChanged(nameof(ScheduleButton));
        ScheduleStatus = error is not null
            ? "Não foi possível alterar o agendamento: " + error
            : IsScheduled
                ? "Ativa: todos os domingos às 10:00 analisa C:\\ e guarda um snapshot. Nunca limpa nada."
                : "Desativada.";
    }

    private static void Open(string path) => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
}
