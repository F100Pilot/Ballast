using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using DiskDoctor.App.Mvvm;
using DiskDoctor.App.Services;
using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Suggestions;

namespace DiskDoctor.App.ViewModels;

public enum WizardStep
{
    Choose,
    Review,
    Confirm,
    Result,
}

public sealed record WarningItem(string Text, bool IsSevere);

/// <summary>One suggestion card in step 1. Never preselected (US-10.3).</summary>
public sealed class SuggestionCardViewModel(Suggestion suggestion, long maxBytes, DriveStatus? drive = null) : ObservableObject
{
    private bool _isSelected;

    public Suggestion Suggestion { get; } = suggestion;

    public Rule Rule => Suggestion.Rule;

    public string Name => Rule.Name;

    public string ClassificationLabel => Palette.ClassificationLabel(Rule.Classification);

    public Brush ClassificationBrush => Palette.Classification(Rule.Classification);

    public Brush GroupBrush => Palette.Group(Rule.Group);

    public string Estimate => ByteFormatter.Format(Suggestion.EstimatedApparentBytes);

    public string Reclaimable => ByteFormatter.Format(Suggestion.EstimatedReclaimableBytes);

    /// <summary>"≈ 1,2 % de C:" — how much of the disk this category gives back.</summary>
    public string DiskShare => drive is null ? string.Empty : $"≈ {ByteFormatter.FormatShare(Suggestion.EstimatedReclaimableBytes, drive.TotalBytes)} de {drive.Root.TrimEnd('\\')}";

    public double ReclaimableFraction => (double)Suggestion.EstimatedReclaimableBytes / Math.Max(1, maxBytes);

    public double SharedFraction => (double)(Suggestion.EstimatedApparentBytes - Suggestion.EstimatedReclaimableBytes) / Math.Max(1, maxBytes);

    public string Method => Rule.Method switch
    {
        CleanupMethod.Command => "Comando oficial: " + CommandCatalog.Find(Rule.CleanupCommandId)?.DisplayText,
        CleanupMethod.Recycle => "Mover para a Reciclagem",
        _ => "Só sugestão: a app não apaga",
    };

    public string Regeneration => Rule.Regeneration + (Rule.RegenerationCost is { } cost ? " " + cost : string.Empty);

    public IReadOnlyList<WarningItem> Warnings { get; } = BuildWarnings(suggestion);

    public string AutomationName => $"{Name}, {ClassificationLabel}, cerca de {Estimate}, recuperável {Reclaimable}.";

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    private static List<WarningItem> BuildWarnings(Suggestion s)
    {
        var list = new List<WarningItem>();
        foreach (var w in s.Warnings)
        {
            list.Add(w switch
            {
                SuggestionWarning.SharedByHardlinks => new WarningItem($"{ByteFormatter.Format(s.EstimatedApparentBytes - s.EstimatedReclaimableBytes)} partilhados por hardlinks (ex.: venvs) não vão ser libertados.", true),
                SuggestionWarning.RecentlyModified => new WarningItem("Tem itens alterados nos últimos 7 dias.", true),
                SuggestionWarning.MayRequireAdmin => new WarningItem("Alguns itens podem exigir permissões de administrador.", false),
                SuggestionWarning.LargeItem => new WarningItem("Inclui itens com mais de 10 GB: confirmas um a um.", true),
                _ => new WarningItem("Estimativa da análise; a lista exata aparece no passo seguinte.", false),
            });
        }

        if (s.Rule.Notes is { } notes)
        {
            list.Add(new WarningItem(notes, false));
        }

        return list;
    }
}

public sealed class PlanItemViewModel(CleanupItem item, Action changed) : ObservableObject
{
    private bool _isSelected = item.SelectedByDefault;

    public CleanupItem Item { get; } = item;

    public string Path => Item.Path;

    public string Name => WinPath.GetName(Item.Path);

    public string Folder => WinPath.GetParent(Item.Path) ?? string.Empty;

    public string Size => ByteFormatter.Format(Item.ApparentBytes);

    public string Reclaimable => ByteFormatter.Format(Item.ReclaimableBytes);

    public string Modified => Item.LastWriteUtc == DateTime.MinValue ? "—" : Item.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public string Badges => string.Join(" · ", new[] { Item.IsRecent ? "Recente" : null, Item.IsLarge ? "> 10 GB" : null, Item.ReclaimableBytes < Item.ApparentBytes ? "Hardlinks" : null }.OfType<string>());

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                changed();
            }
        }
    }
}

public sealed class LockerViewModel : ObservableObject
{
    private readonly Action<LockerViewModel> _terminate;
    private bool _isConfirming;
    private string _state = string.Empty;

    public LockerViewModel(LockingProcess process, Action<LockerViewModel> terminate)
    {
        Process = process;
        _terminate = terminate;
        AskTerminateCommand = new RelayCommand(() => IsConfirming = true, () => !IsTerminated);
        ConfirmTerminateCommand = new RelayCommand(() => _terminate(this), () => IsConfirming);
        CancelTerminateCommand = new RelayCommand(() => IsConfirming = false);
    }

    public LockingProcess Process { get; }

    public string Pid => Process.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string Name => Process.Name;

    public string CommandLine => Process.CommandLine ?? "(indisponível: requer admin)";

    public string ExecutablePath => Process.ExecutablePath ?? "—";

    public string LaunchedBy => Process.ParentName is { } p ? $"{p} (PID {Process.ParentProcessId})" : "desconhecido";

    public string Reason => Process.Reason switch
    {
        LockReason.OpenFile => "Ficheiro aberto",
        LockReason.ExecutableInside => "Executável dentro da pasta",
        LockReason.CommandLineReference => "Referência na command line",
        _ => "Processo da ferramenta",
    };

    public bool IsTerminated { get; set; }

    public bool IsConfirming
    {
        get => _isConfirming;
        set => Set(ref _isConfirming, value);
    }

    public string State
    {
        get => _state;
        set => Set(ref _state, value);
    }

    public ICommand AskTerminateCommand { get; }

    public ICommand ConfirmTerminateCommand { get; }

    public ICommand CancelTerminateCommand { get; }
}

public enum CategoryState
{
    Pending,
    Running,
    Done,
    Blocked,
}

/// <summary>Review + confirmation of one category: exact list, per-item selection and the anti-accident gate.</summary>
public sealed class CategoryReviewViewModel : ObservableObject
{
    private readonly DiskDoctorService _service;
    private readonly ConfirmationGate _gate;
    private CategoryState _state = CategoryState.Pending;
    private string _resultText = string.Empty;
    private bool _acknowledged;
    private string _typed = string.Empty;
    private bool _permanent;

    private readonly Action<CategoryExecutionResult>? _executed;

    public CategoryReviewViewModel(CategoryPlan plan, DiskDoctorService service, Action<CategoryExecutionResult>? executed = null)
    {
        _executed = executed;
        Plan = plan;
        _service = service;
        _gate = new ConfirmationGate(service.Time);
        foreach (var item in plan.Items)
        {
            Items.Add(new PlanItemViewModel(item, Recalculate));
        }

        ExecuteCommand = new AsyncCommand(ExecuteAsync, () => CanExecute && State is CategoryState.Pending or CategoryState.Blocked);
        SelectAllSafeCommand = new RelayCommand(() => SetAll(true), () => IsSafe || plan.Rule.IsManual);
        SelectNoneCommand = new RelayCommand(() => SetAll(false));
    }

    public CategoryPlan Plan { get; }

    public string Title => Plan.Rule.Name;

    public string ClassificationLabel => Plan.Rule.IsManual ? "SELEÇÃO MANUAL" : Palette.ClassificationLabel(Plan.Rule.Classification);

    public Brush ClassificationBrush => Palette.Classification(Plan.Rule.Classification);

    public bool IsSafe => Plan.Rule.Classification == Classification.Safe;

    public bool IsCommand => Plan.Method == CleanupMethod.Command;

    public bool CanBePermanent => Plan.Method == CleanupMethod.Recycle;

    public bool IsActionable => Plan.IsActionable;

    public string MethodText => Plan.Method switch
    {
        CleanupMethod.Command => $"Comando oficial \"{Plan.Command!.DisplayText}\"",
        CleanupMethod.Recycle => "Mover para a Reciclagem",
        _ => "Não é possível limpar",
    };

    public string ExecutablePath => Plan.ResolvedExecutable ?? string.Empty;

    public ObservableCollection<PlanItemViewModel> Items { get; } = [];

    public IReadOnlyList<WarningItem> Warnings => Plan.Warnings.Select(w => new WarningItem(w.Message, w.Kind is PlanWarningKind.SharedByHardlinks or PlanWarningKind.ToolMissing or PlanWarningKind.LargeItems or PlanWarningKind.RecentItems)).ToList();

    public IReadOnlyList<ExcludedItem> Excluded => Plan.Excluded;

    public ObservableCollection<LockerViewModel> Lockers { get; } = [];

    public ICommand ExecuteCommand { get; }

    public ICommand SelectAllSafeCommand { get; }

    public ICommand SelectNoneCommand { get; }

    public IReadOnlyList<string> SelectedPaths => Items.Where(i => i.IsSelected).Select(i => i.Path).ToList();

    public int SelectedCount => Items.Count(i => i.IsSelected);

    public string SelectionSummary =>
        $"{SelectedCount} de {Items.Count} itens · {ByteFormatter.Format(Items.Where(i => i.IsSelected).Sum(i => i.Item.ApparentBytes))} · liberta ≈ {ByteFormatter.Format(SelectedReclaimable)}";

    public long SelectedReclaimable => Items.Where(i => i.IsSelected).Sum(i => i.Item.ReclaimableBytes);

    public string DestinationText => IsCommand
        ? $"O comando corre sobre {string.Join(", ", Plan.Locations)}."
        : Permanent ? "Os itens vão ser eliminados permanentemente. Não há forma de os recuperar." : "Os itens vão para a Reciclagem e podem ser restaurados.";

    public bool Acknowledged
    {
        get => _acknowledged;
        set
        {
            if (Set(ref _acknowledged, value))
            {
                _gate.Acknowledge(value);
                Tick();
            }
        }
    }

    public bool Permanent
    {
        get => _permanent;
        set
        {
            if (Set(ref _permanent, value && CanBePermanent))
            {
                _gate.Mode = _permanent ? DeletionMode.Permanent : DeletionMode.RecycleBin;
                Acknowledged = false;
                OnPropertyChanged(nameof(DestinationText));
                Tick();
            }
        }
    }

    public string TypedConfirmation
    {
        get => _typed;
        set
        {
            if (Set(ref _typed, value))
            {
                _gate.TypedConfirmation = value;
                Tick();
            }
        }
    }

    public bool CanExecute => SelectedCount > 0 && _gate.CanExecute;

    public string ExecuteLabel
    {
        get
        {
            if (!_gate.IsAcknowledged)
            {
                return Permanent ? "Eliminar permanentemente" : IsCommand ? "Executar comando" : "Mover para a Reciclagem";
            }

            var remaining = (int)Math.Ceiling(_gate.Remaining.TotalSeconds);
            if (remaining > 0)
            {
                return $"Aguarda {remaining} s…";
            }

            return Permanent ? "Eliminar permanentemente" : IsCommand ? "Executar comando" : "Mover para a Reciclagem";
        }
    }

    public CategoryState State
    {
        get => _state;
        private set
        {
            if (Set(ref _state, value))
            {
                OnPropertyChanged(nameof(IsBlocked));
                OnPropertyChanged(nameof(IsDone));
            }
        }
    }

    public bool IsBlocked => State == CategoryState.Blocked;

    public bool IsDone => State == CategoryState.Done;

    public CategoryExecutionResult? Result { get; private set; }

    public string ResultText
    {
        get => _resultText;
        private set => Set(ref _resultText, value);
    }

    public void Tick()
    {
        OnPropertyChanged(nameof(CanExecute));
        OnPropertyChanged(nameof(ExecuteLabel));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Recalculate()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectionSummary));
        Tick();
    }

    private void SetAll(bool value)
    {
        foreach (var item in Items)
        {
            // Bulk selection never picks recent or >10 GB items: those are always one-by-one.
            item.IsSelected = value && !item.Item.IsRecent && !item.Item.IsLarge;
        }
    }

    private async Task ExecuteAsync()
    {
        State = CategoryState.Running;
        var mode = Permanent ? DeletionMode.Permanent : DeletionMode.RecycleBin;
        var result = await _service.ExecuteAsync(Plan, SelectedPaths, mode, CancellationToken.None).ConfigureAwait(true);
        Result = result;
        _executed?.Invoke(result);
        Lockers.Clear();
        if (result.Outcome == CategoryOutcome.Blocked)
        {
            foreach (var l in result.Lockers)
            {
                Lockers.Add(new LockerViewModel(l, Terminate));
            }

            ResultText = "Em uso: nada foi apagado.";
            State = CategoryState.Blocked;
            return;
        }

        var failed = result.Items.Count(i => i.Result is ActionResult.Error or ActionResult.Denied or ActionResult.CommandFailed);
        ResultText = result.Outcome switch
        {
            CategoryOutcome.Completed => $"Concluído: {ByteFormatter.Format(result.FreedBytes)} {(IsCommand ? "libertados" : mode == DeletionMode.Permanent ? "eliminados" : "movidos para a Reciclagem")}.",
            CategoryOutcome.PartiallyCompleted => $"Parcial: {ByteFormatter.Format(result.FreedBytes)} tratados, {failed} falharam (ver log).",
            CategoryOutcome.Refused => "Recusado pelas regras de segurança. Ver log.",
            _ => $"Falhou: {(result.Items.Count > 0 ? result.Items[0].Message : null) ?? "ver log"}.",
        };
        State = CategoryState.Done;
    }

    private void Terminate(LockerViewModel locker)
    {
        var outcome = _service.TerminateProcess(locker.Process.ProcessId);
        locker.IsConfirming = false;
        locker.IsTerminated = outcome.Succeeded;
        locker.State = outcome.Succeeded ? "Terminado" : "Não foi possível terminar: " + outcome.Message;
    }
}

/// <summary>"Limpeza" wizard (US-6.x, US-7.x, US-10.2, US-10.3).</summary>
public sealed class CleanupViewModel : ObservableObject
{
    private readonly DiskDoctorService _service;
    private readonly SessionState _session;
    private readonly DispatcherTimer _timer;
    private WizardStep _step;
    private bool _isBusy;
    private string _busyText = string.Empty;

    public CleanupViewModel(DiskDoctorService service, SessionState session)
    {
        _service = service;
        _session = session;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) =>
        {
            foreach (var c in Categories)
            {
                c.Tick();
            }
        };
        PreviewCommand = new AsyncCommand(PreviewAsync, () => Cards.Any(c => c.IsSelected) && !IsBusy);
        BackCommand = new RelayCommand(Back, () => Step is WizardStep.Review or WizardStep.Confirm);
        ToConfirmCommand = new RelayCommand(() => GoTo(WizardStep.Confirm), () => Step == WizardStep.Review && Categories.Any(c => c.IsActionable && c.SelectedCount > 0));
        FinishCommand = new RelayCommand(() => GoTo(WizardStep.Result), () => Step == WizardStep.Confirm && Categories.Any(c => c.IsDone));
        StartOverCommand = new RelayCommand(StartOver);
        session.ScanCompleted += (_, _) => StartOver();
        StartOver();
    }

    public ObservableCollection<SuggestionCardViewModel> Cards { get; } = [];

    public ObservableCollection<Suggestion> Advice { get; } = [];

    public ObservableCollection<CategoryReviewViewModel> Categories { get; } = [];

    public ICommand PreviewCommand { get; }

    public ICommand BackCommand { get; }

    public ICommand ToConfirmCommand { get; }

    public ICommand FinishCommand { get; }

    public ICommand StartOverCommand { get; }

    public bool HasScan => _session.LastScan is not null;

    public WizardStep Step
    {
        get => _step;
        private set
        {
            if (Set(ref _step, value))
            {
                OnPropertyChanged(nameof(StepIndex));
                OnPropertyChanged(nameof(ConfirmCategories));
                OnPropertyChanged(nameof(ResultSummary));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public int StepIndex => (int)Step;

    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    public string BusyText
    {
        get => _busyText;
        private set => Set(ref _busyText, value);
    }

    public string SelectionSummary
    {
        get
        {
            var selected = Cards.Where(c => c.IsSelected).ToList();
            return selected.Count == 0
                ? "Nada selecionado. Marca as categorias que queres pré-visualizar."
                : $"{selected.Count} categoria(s) · estimativa {ByteFormatter.Format(selected.Sum(c => c.Suggestion.EstimatedReclaimableBytes))} recuperáveis";
        }
    }

    public IReadOnlyList<CategoryReviewViewModel> ConfirmCategories => Categories.Where(c => c.IsActionable && c.SelectedCount > 0).ToList();

    public string ResultSummary
    {
        get
        {
            var done = Categories.Where(c => c.Result is not null).ToList();
            var freed = done.Sum(c => c.Result!.FreedBytes);
            return done.Count == 0 ? string.Empty : $"{ByteFormatter.Format(freed)} tratados em {done.Count} categoria(s). Registo: {_service.LogDirectory}";
        }
    }

    public void StartOver()
    {
        Cards.Clear();
        Advice.Clear();
        Categories.Clear();
        var suggestions = _session.Suggestions;
        var cleanup = suggestions.Where(s => s.Kind == SuggestionKind.Cleanup).ToList();
        var max = cleanup.Count == 0 ? 1 : cleanup.Max(s => s.EstimatedApparentBytes);
        foreach (var s in cleanup)
        {
            var card = new SuggestionCardViewModel(s, max, s.Locations.Count > 0 ? _service.DriveOf(s.Locations[0]) : null);
            card.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SuggestionCardViewModel.IsSelected))
                {
                    OnPropertyChanged(nameof(SelectionSummary));
                    CommandManager.InvalidateRequerySuggested();
                }
            };
            Cards.Add(card);
        }

        foreach (var s in suggestions.Where(s => s.Kind == SuggestionKind.Advice))
        {
            Advice.Add(s);
        }

        OnPropertyChanged(nameof(HasScan));
        OnPropertyChanged(nameof(SelectionSummary));
        GoTo(WizardStep.Choose);
    }

    public async Task PreviewAsync()
    {
        IsBusy = true;
        Categories.Clear();
        try
        {
            foreach (var card in Cards.Where(c => c.IsSelected))
            {
                BusyText = $"A preparar a pré-visualização: {card.Name}…";
                var plan = await Task.Run(() => _service.PlanAsync(card.Rule, CancellationToken.None)).ConfigureAwait(true);
                var category = new CategoryReviewViewModel(plan, _service, r => _ = _session.ApplyCleanupAsync(r));
                category.PropertyChanged += (_, _) => CommandManager.InvalidateRequerySuggested();
                Categories.Add(category);
            }

            GoTo(WizardStep.Review);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    /// <summary>Starts the wizard at "Rever" with items the user picked elsewhere (manual selection).</summary>
    public async Task StartManualAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            return;
        }

        IsBusy = true;
        BusyText = "A preparar a pré-visualização da tua seleção…";
        try
        {
            var plan = await Task.Run(() => _service.PlanAsync(ManualSelection.Create(paths), CancellationToken.None)).ConfigureAwait(true);
            Categories.Clear();
            var category = new CategoryReviewViewModel(plan, _service, r => _ = _session.ApplyCleanupAsync(r));
            category.PropertyChanged += (_, _) => CommandManager.InvalidateRequerySuggested();
            Categories.Add(category);
            GoTo(WizardStep.Review);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    private void Back() => GoTo(Step == WizardStep.Confirm ? WizardStep.Review : WizardStep.Choose);

    private void GoTo(WizardStep step)
    {
        Step = step;
        if (step == WizardStep.Confirm)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }
}
