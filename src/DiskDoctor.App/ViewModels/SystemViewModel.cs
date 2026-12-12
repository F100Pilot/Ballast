using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;

using DiskDoctor.App.Mvvm;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.Suggestions;
using DiskDoctor.Domain.SystemItems;

namespace DiskDoctor.App.ViewModels;

public sealed record ProbeFigure(string Title, string Value, string Detail);

public sealed record AdviceRow(string Title, string Size, string Advice, string Explanation, string ClassificationLabel, Brush ClassificationBrush, string Locations);

/// <summary>"Sistema" (US-8.2): advice the app never applies.</summary>
public sealed class SystemViewModel : ObservableObject, IDisposable
{
    private readonly SessionState _session;
    private readonly ISystemProbe? _probe;
    private CancellationTokenSource? _probeCts;
    private bool _isProbing;
    private string _probeStatus = "Não analisado.";
    private string _probeAdvice = string.Empty;
    private string _rawOutput = string.Empty;
    private bool _showRaw;

    public SystemViewModel(SessionState session, ISystemProbe? probe = null)
    {
        _session = session;
        _probe = probe;
        ProbeCommand = new AsyncCommand(ProbeAsync, () => _probe is not null && !IsProbing, ex => ProbeStatus = "Falhou: " + ex.Message);
        CancelProbeCommand = new RelayCommand(() => _probeCts?.Cancel(), () => IsProbing);
        ToggleRawCommand = new RelayCommand(() => ShowRaw = !ShowRaw, () => RawOutput.Length > 0);
        session.ScanCompleted += (_, _) => Refresh();
        session.ScanUpdated += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<AdviceRow> Advice { get; } = [];

    public bool HasAdvice => Advice.Count > 0;

    /// <summary>US-8.1: "Analisar itens de sistema (requer admin)".</summary>
    public ICommand ProbeCommand { get; }

    public ICommand CancelProbeCommand { get; }

    public ICommand ToggleRawCommand { get; }

    public bool ShowRaw
    {
        get => _showRaw;
        set => Set(ref _showRaw, value);
    }

    public bool CanProbe => _probe is not null;

    public ObservableCollection<ProbeFigure> ProbeFigures { get; } = [];

    public bool IsProbing
    {
        get => _isProbing;
        private set => Set(ref _isProbing, value);
    }

    public string ProbeStatus
    {
        get => _probeStatus;
        private set => Set(ref _probeStatus, value);
    }

    /// <summary>US-8.2: what the user can do; the app applies none of it.</summary>
    public string ProbeAdvice
    {
        get => _probeAdvice;
        private set => Set(ref _probeAdvice, value);
    }

    /// <summary>Untrusted command output, shown as-is in "Detalhes" (always, and as the fallback when not recognised).</summary>
    public string RawOutput
    {
        get => _rawOutput;
        private set => Set(ref _rawOutput, value);
    }

    public void Dispose()
    {
        _probeCts?.Cancel();
        _probeCts?.Dispose();
        _probeCts = null;
    }

    public async Task ProbeAsync()
    {
        if (_probe is null)
        {
            return;
        }

        IsProbing = true;
        ProbeStatus = "A aguardar a autorização do Windows (UAC)… O DISM pode demorar alguns minutos.";
        ProbeFigures.Clear();
        ProbeAdvice = string.Empty;
        RawOutput = string.Empty;
        _probeCts = new CancellationTokenSource();
        try
        {
            var result = await _probe.RunAsync(_probeCts.Token).ConfigureAwait(true);
            Show(result);
        }
        catch (OperationCanceledException)
        {
            ProbeStatus = "Não analisado (cancelado).";
        }
        finally
        {
            _probeCts.Dispose();
            _probeCts = null;
            IsProbing = false;
        }
    }

    private void Show(SystemProbeResult result)
    {
        switch (result.Status)
        {
            case Domain.SystemItems.ProbeStatus.Declined:
                ProbeStatus = "Não analisado (elevação recusada).";
                return;
            case Domain.SystemItems.ProbeStatus.Failed or Domain.SystemItems.ProbeStatus.Unavailable:
                ProbeStatus = "Não analisado: " + (result.Message ?? "erro desconhecido") + ".";
                return;
        }

        var advice = new List<string>();
        var vss = result.Outputs.FirstOrDefault(o => o.CommandId == Domain.SystemItems.ProbeCommand.ShadowStorageId);
        var dism = result.Outputs.FirstOrDefault(o => o.CommandId == Domain.SystemItems.ProbeCommand.ComponentStoreId);
        var shadows = ProbeParsers.ParseShadowStorage(vss?.StdOut);
        foreach (var s in shadows)
        {
            var max = s.MaximumBytes is { } m ? ByteFormatter.Format(m) : "sem limite";
            ProbeFigures.Add(new ProbeFigure($"Pontos de restauro {s.Volume}", ByteFormatter.Format(s.UsedBytes), $"usados · {ByteFormatter.Format(s.AllocatedBytes)} reservados · máximo {max}"));
        }

        if (shadows.Count > 0)
        {
            advice.Add("Pontos de restauro: para reduzir, Propriedades do Sistema > Proteção do Sistema > Configurar > Utilização máxima. Apagar todos remove a possibilidade de restaurar.");
        }

        var store = ProbeParsers.ParseComponentStore(dism?.StdOut);
        if (store is not null)
        {
            ProbeFigures.Add(new ProbeFigure("WinSxS (real)", ByteFormatter.Format(store.ActualBytes), $"o Explorador mostra {ByteFormatter.Format(store.ReportedBytes)}; {ByteFormatter.Format(store.SharedWithWindowsBytes)} são partilhados com o Windows"));
            ProbeFigures.Add(new ProbeFigure("WinSxS recuperável", ByteFormatter.Format(store.ReclaimableBytes), $"cópias de segurança e cache · {store.ReclaimablePackages?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"} pacotes"));
            advice.Add(store.CleanupRecommended == true
                ? "WinSxS: o Windows recomenda limpeza. Usa Limpeza do Disco > Limpar ficheiros do sistema, ou \"DISM /Online /Cleanup-Image /StartComponentCleanup\" num terminal de administrador."
                : "WinSxS: o Windows não recomenda limpeza agora. Não apagues ficheiros desta pasta à mão.");
        }

        ProbeAdvice = advice.Count == 0 ? string.Empty : string.Join("\n", advice) + "\nA app não aplica nenhuma destas alterações.";
        RawOutput = string.Join("\n\n", result.Outputs.Select(o => $"> {o.CommandId} (código {o.ExitCode}{(o.TimedOut ? ", tempo esgotado" : string.Empty)})\n{o.StdOut}{o.StdErr}"));
        ProbeStatus = shadows.Count == 0 && store is null
            ? "Resultado não reconhecido: vê o texto em Detalhes."
            : "Analisado agora. Valores medidos pelo Windows (vssadmin e DISM).";
    }

    public void Refresh()
    {
        Advice.Clear();
        foreach (var s in _session.Suggestions.Where(s => s.Advice is not null).OrderByDescending(s => s.EstimatedApparentBytes))
        {
            var locations = string.Join("\n", s.Locations.Take(3)) + (s.Locations.Count > 3 ? $"\n+{s.Locations.Count - 3}" : string.Empty);
            Advice.Add(new AdviceRow(s.Rule.Name, ByteFormatter.Format(s.EstimatedApparentBytes), s.Advice!, s.Rule.Explanation,
                Palette.ClassificationLabel(s.Rule.Classification), Palette.Classification(s.Rule.Classification), locations));
        }

        OnPropertyChanged(nameof(HasAdvice));
    }
}
