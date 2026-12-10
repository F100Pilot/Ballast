using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Safety;

namespace DiskDoctor.Domain.Cleanup;

public enum DeletionMode
{
    RecycleBin,
    Permanent,
}

public enum CategoryOutcome
{
    Completed,
    PartiallyCompleted,
    Blocked,
    Refused,
    Failed,
    Cancelled,
}

public sealed record ItemExecutionResult(string Path, ActionResult Result, long FreedBytes, string? Message);

public sealed record CategoryExecutionResult(
    CategoryOutcome Outcome,
    IReadOnlyList<ItemExecutionResult> Items,
    IReadOnlyList<LockingProcess> Lockers,
    CommandResult? CommandOutput,
    long FreedBytes);

/// <summary>
/// Executes one confirmed category following the fixed pipeline of ADR-0005:
/// deny-list (requested + canonical path) → reparse exclusion → lock detection → revalidation → act → log.
/// Every decision, including refusals, is written to the action log.
/// </summary>
public sealed class CleanupExecutor
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(10);

    private readonly DenyList _denyList;
    private readonly IPathCanonicalizer _canonicalizer;
    private readonly IDirectoryReader _reader;
    private readonly ILockDetector _locks;
    private readonly IRecycler _recycler;
    private readonly ICommandRunner _commands;
    private readonly IFreeSpaceProbe _freeSpace;
    private readonly IActionLog _log;
    private readonly TimeProvider _time;

    public CleanupExecutor(
        DenyList denyList,
        IPathCanonicalizer canonicalizer,
        IDirectoryReader reader,
        ILockDetector locks,
        IRecycler recycler,
        ICommandRunner commands,
        IFreeSpaceProbe freeSpace,
        IActionLog log,
        TimeProvider time)
    {
        _denyList = denyList ?? throw new ArgumentNullException(nameof(denyList));
        _canonicalizer = canonicalizer ?? throw new ArgumentNullException(nameof(canonicalizer));
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _locks = locks ?? throw new ArgumentNullException(nameof(locks));
        _recycler = recycler ?? throw new ArgumentNullException(nameof(recycler));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        _freeSpace = freeSpace ?? throw new ArgumentNullException(nameof(freeSpace));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <param name="plan">The dry-run plan the user reviewed.</param>
    /// <param name="selectedPaths">Items explicitly selected by the user; anything else is ignored.</param>
    /// <param name="mode">Recycle Bin unless the user passed the second (typed) confirmation.</param>
    public async Task<CategoryExecutionResult> ExecuteAsync(
        CategoryPlan plan,
        IReadOnlyCollection<string> selectedPaths,
        DeletionMode mode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(selectedPaths);
        var actionId = Guid.NewGuid();
        var rule = plan.Rule;
        var methodName = plan.Method == CleanupMethod.Command ? "command" : mode == DeletionMode.Permanent ? "permanent" : "recycle";
        var selected = new HashSet<string>(selectedPaths.Select(p => WinPath.Normalize(p) ?? p), StringComparer.OrdinalIgnoreCase);
        var results = new List<ItemExecutionResult>();

        void Log(string path, ActionResult result, long estimated, long? freed, int? code = null, string? detail = null) =>
            _log.Append(new ActionLogEntry(_time.GetUtcNow().UtcDateTime, actionId, rule.Id, path, methodName, estimated, freed, result, code, detail));

        // Selected paths that are not plan items (e.g. a manual choice) are still checked and logged, never acted on blindly.
        var planned = plan.Items.ToDictionary(i => WinPath.Normalize(i.Path) ?? i.Path, StringComparer.OrdinalIgnoreCase);
        var work = new List<(string Path, long Estimated)>();
        foreach (var path in selected)
        {
            var estimated = planned.TryGetValue(path, out var item) ? item.ReclaimableBytes : 0;
            var refusal = CheckItem(rule, path);
            if (refusal is not null)
            {
                Log(path, refusal.Value.Result, estimated, 0, detail: refusal.Value.Reason);
                results.Add(new ItemExecutionResult(path, refusal.Value.Result, 0, refusal.Value.Reason));
                continue;
            }

            if (!planned.ContainsKey(path))
            {
                const string Reason = "Item fora do plano revisto: ignorado.";
                Log(path, ActionResult.Skipped, 0, 0, detail: Reason);
                results.Add(new ItemExecutionResult(path, ActionResult.Skipped, 0, Reason));
                continue;
            }

            work.Add((path, estimated));
        }

        if (rule.Classification == Classification.Protected || !rule.IsActionable || plan.Method == CleanupMethod.None)
        {
            foreach (var (path, estimated) in work)
            {
                const string Reason = "Categoria protegida ou sem método de limpeza.";
                Log(path, ActionResult.Denied, estimated, 0, detail: Reason);
                results.Add(new ItemExecutionResult(path, ActionResult.Denied, 0, Reason));
            }

            return new CategoryExecutionResult(CategoryOutcome.Refused, results, [], null, 0);
        }

        if (work.Count == 0)
        {
            return new CategoryExecutionResult(results.Count > 0 ? CategoryOutcome.Refused : CategoryOutcome.Completed, results, [], null, 0);
        }

        // Lock detection: if anything uses the target, nothing in the category is touched (US-7.1).
        var lockTargets = plan.Method == CleanupMethod.Command ? plan.Locations : work.Select(w => w.Path).ToList();
        var tools = plan.Command is null ? Array.Empty<string>() : new[] { plan.Command.Executable };
        var lockers = await _locks.FindLockersAsync(new LockQuery(lockTargets, tools), cancellationToken).ConfigureAwait(false);
        if (lockers.Count > 0)
        {
            var detail = "Em uso por: " + string.Join(", ", lockers.Select(l => $"{l.Name} (PID {l.ProcessId})"));
            foreach (var (path, estimated) in work)
            {
                Log(path, ActionResult.Blocked, estimated, 0, detail: detail);
                results.Add(new ItemExecutionResult(path, ActionResult.Blocked, 0, detail));
            }

            return new CategoryExecutionResult(CategoryOutcome.Blocked, results, lockers, null, 0);
        }

        if (plan.Method == CleanupMethod.Command)
        {
            return await RunCommandAsync(plan, work, results, Log, cancellationToken).ConfigureAwait(false);
        }

        long freedTotal = 0;
        foreach (var (path, estimated) in work)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                Log(path, ActionResult.Cancelled, estimated, 0);
                results.Add(new ItemExecutionResult(path, ActionResult.Cancelled, 0, "Cancelado."));
                continue;
            }

            // Revalidate immediately before acting (TOCTOU mitigation).
            var refusal = CheckItem(rule, path);
            if (refusal is not null)
            {
                Log(path, refusal.Value.Result, estimated, 0, detail: refusal.Value.Reason);
                results.Add(new ItemExecutionResult(path, refusal.Value.Result, 0, refusal.Value.Reason));
                continue;
            }

            var outcome = mode == DeletionMode.Permanent ? _recycler.DeletePermanently(path) : _recycler.MoveToRecycleBin(path);
            if (outcome.Succeeded)
            {
                var result = mode == DeletionMode.Permanent ? ActionResult.Deleted : ActionResult.Recycled;
                freedTotal += estimated;
                Log(path, result, estimated, estimated);
                results.Add(new ItemExecutionResult(path, result, estimated, null));
            }
            else
            {
                Log(path, ActionResult.Error, estimated, 0, outcome.ErrorCode, outcome.Message);
                results.Add(new ItemExecutionResult(path, ActionResult.Error, 0, outcome.Message));
            }
        }

        return new CategoryExecutionResult(Summarize(results), results, [], null, freedTotal);
    }

    private async Task<CategoryExecutionResult> RunCommandAsync(
        CategoryPlan plan,
        List<(string Path, long Estimated)> work,
        List<ItemExecutionResult> results,
        Action<string, ActionResult, long, long?, int?, string?> log,
        CancellationToken ct)
    {
        var spec = plan.Command!;
        var target = plan.Locations.Count > 0 ? plan.Locations[0] : work[0].Path;
        var estimated = work.Sum(w => w.Estimated);
        var executable = _commands.ResolveExecutable(spec.Executable);
        if (executable is null || !WinPath.AreSame(executable, plan.ResolvedExecutable ?? string.Empty))
        {
            const string Reason = "O executável mudou desde a pré-visualização: execução cancelada.";
            log(target, ActionResult.Skipped, estimated, 0, null, Reason);
            results.Add(new ItemExecutionResult(target, ActionResult.Skipped, 0, Reason));
            return new CategoryExecutionResult(CategoryOutcome.Refused, results, [], null, 0);
        }

        var before = _freeSpace.GetFreeBytes(target);
        var output = await _commands.RunAsync(executable, spec.Arguments, CommandTimeout, ct).ConfigureAwait(false);
        var after = _freeSpace.GetFreeBytes(target);
        long freed = before is { } b && after is { } a ? Math.Max(0, a - b) : 0;
        var result = output.Succeeded ? ActionResult.CommandSucceeded : ActionResult.CommandFailed;
        var detail = output.TimedOut ? "Tempo limite excedido." : $"exit {output.ExitCode}";
        log(target, result, estimated, freed, output.ExitCode, $"{spec.DisplayText}: {detail}");
        results.Add(new ItemExecutionResult(target, result, freed, detail));
        return new CategoryExecutionResult(output.Succeeded ? CategoryOutcome.Completed : CategoryOutcome.Failed, results, [], output, freed);
    }

    private (ActionResult Result, string Reason)? CheckItem(Rule rule, string path)
    {
        if (rule.Classification == Classification.Protected)
        {
            return (ActionResult.Denied, "Regra PROTECTED.");
        }

        var canonical = _canonicalizer.Canonicalize(path);
        var decision = _denyList.Check(path, canonical ?? path);
        if (decision.IsDenied)
        {
            return (ActionResult.Denied, $"Deny-list: {decision.Reason}.");
        }

        if (canonical is null)
        {
            return (ActionResult.Skipped, "O item já não existe.");
        }

        if (_reader.GetEntry(path) is { IsLink: true })
        {
            return (ActionResult.Skipped, "Ligação (junction/symlink): nunca é apagada.");
        }

        return null;
    }

    private static CategoryOutcome Summarize(List<ItemExecutionResult> results)
    {
        var ok = results.Count(r => r.Result is ActionResult.Recycled or ActionResult.Deleted);
        if (results.Any(r => r.Result == ActionResult.Cancelled))
        {
            return CategoryOutcome.Cancelled;
        }

        return ok == results.Count ? CategoryOutcome.Completed : ok == 0 ? CategoryOutcome.Failed : CategoryOutcome.PartiallyCompleted;
    }
}
