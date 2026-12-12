using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Safety;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.Domain.Cleanup;

/// <summary>Builds the dry-run plan for one category (US-6.1). Never modifies anything.</summary>
public sealed class CleanupPlanner
{
    public static readonly TimeSpan RecentThreshold = TimeSpan.FromDays(7);
    public const long LargeItemThreshold = 10L * 1024 * 1024 * 1024;
    private static readonly TimeSpan LocateTimeout = TimeSpan.FromSeconds(15);

    private readonly IDirectoryReader _reader;
    private readonly IFileIdentityProvider _identity;
    private readonly ICommandRunner _commands;
    private readonly DenyList _denyList;
    private readonly ISystemEnvironment _environment;
    private readonly TimeProvider _time;
    private readonly Scanner _scanner;

    public CleanupPlanner(
        IDirectoryReader reader,
        IFileIdentityProvider identity,
        ICommandRunner commands,
        DenyList denyList,
        ISystemEnvironment environment,
        TimeProvider time)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _identity = identity ?? throw new ArgumentNullException(nameof(identity));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        _denyList = denyList ?? throw new ArgumentNullException(nameof(denyList));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _scanner = new Scanner(reader, identity, time);
    }

    public async Task<CategoryPlan> PlanAsync(Rule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var warnings = new List<PlanWarning>();
        var excluded = new List<ExcludedItem>();
        var now = _time.GetUtcNow().UtcDateTime;

        var (method, command, executable) = ResolveMethod(rule, warnings);
        var located = await LocateAsync(rule, warnings, cancellationToken).ConfigureAwait(false);

        var candidates = new List<(string Path, FsEntry Entry)>();
        if (rule.Target == TargetKind.Directory && method != CleanupMethod.Command)
        {
            foreach (var (path, _) in located)
            {
                try
                {
                    candidates.AddRange(_reader.Enumerate(path).Select(e => (WinPath.Combine(path, e.Name), e)));
                }
                catch (DirectoryReadException ex)
                {
                    warnings.Add(new PlanWarning(PlanWarningKind.LocateFailed, $"Não foi possível ler {path} ({ex.Error})."));
                }
            }
        }
        else
        {
            candidates.AddRange(located.Where(l => rule.Target != TargetKind.Files || !l.Entry.IsDirectory));
        }

        var items = new List<CleanupItem>();
        var tooNew = 0;
        foreach (var (path, entry) in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.IsLink)
            {
                excluded.Add(new ExcludedItem(path, "Ligação (junction/symlink): nunca é seguida nem apagada."));
                continue;
            }

            if (entry.IsCloudOnly)
            {
                excluded.Add(new ExcludedItem(path, "Só existe na cloud: não ocupa espaço local."));
                continue;
            }

            var decision = _denyList.Check(path);
            if (decision.IsDenied)
            {
                var hint = decision.Entry is { Kind: DenyKind.Node } denied && WinPath.AreSame(denied.Path, path)
                    ? " Só o conteúdo pode ser limpo: entra na pasta e seleciona os itens."
                    : string.Empty;
                excluded.Add(new ExcludedItem(path, $"Protegido: {decision.Reason}.{hint}"));
                continue;
            }

            var item = await MeasureAsync(path, entry, cancellationToken).ConfigureAwait(false);
            if (rule.MinAgeHours > 0 && item.LastWriteUtc > now - TimeSpan.FromHours(rule.MinAgeHours))
            {
                tooNew++;
                continue;
            }

            var isRecent = item.LastWriteUtc > now - RecentThreshold;
            items.Add(item with
            {
                IsRecent = isRecent,
                IsLarge = item.ApparentBytes >= LargeItemThreshold,
                SelectedByDefault = rule.Classification == Classification.Safe || rule.IsManual,
            });
        }

        items.Sort((a, b) => b.ApparentBytes.CompareTo(a.ApparentBytes));
        AddWarnings(rule, method, items, tooNew, warnings);
        return new CategoryPlan(rule, method, command, executable, located.Select(l => l.Path).ToList(), items, excluded, warnings);
    }

    private (CleanupMethod Method, CommandSpec? Command, string? Executable) ResolveMethod(Rule rule, List<PlanWarning> warnings)
    {
        if (!rule.IsActionable)
        {
            return (CleanupMethod.None, null, null);
        }

        if (rule.Method != CleanupMethod.Command)
        {
            return (rule.Method, null, null);
        }

        var spec = CommandCatalog.Find(rule.CleanupCommandId)!;
        var executable = _commands.ResolveExecutable(spec.Executable);
        if (executable is not null)
        {
            warnings.Add(new PlanWarning(PlanWarningKind.WholeCacheCommand, $"Vai ser executado o comando oficial \"{spec.DisplayText}\", que limpa a cache inteira."));
            return (CleanupMethod.Command, spec, executable);
        }

        if (rule.FallbackMethod == CleanupMethod.Recycle)
        {
            warnings.Add(new PlanWarning(PlanWarningKind.ToolMissing, $"\"{spec.Executable}\" não foi encontrado no PATH. Alternativa: mover o conteúdo para a Reciclagem."));
            return (CleanupMethod.Recycle, null, null);
        }

        warnings.Add(new PlanWarning(PlanWarningKind.ToolMissing, $"\"{spec.Executable}\" não foi encontrado no PATH e esta cache só deve ser limpa pela ferramenta oficial."));
        return (CleanupMethod.None, null, null);
    }

    private async Task<List<(string Path, FsEntry Entry)>> LocateAsync(Rule rule, List<PlanWarning> warnings, CancellationToken ct)
    {
        if (CommandCatalog.Find(rule.LocateCommandId) is { } locate && _commands.ResolveExecutable(locate.Executable) is { } exe)
        {
            var result = await _commands.RunAsync(exe, locate.Arguments, LocateTimeout, ct).ConfigureAwait(false);
            var line = result.StandardOutput.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
            if (result.Succeeded && WinPath.Normalize(line) is { } path && _reader.GetEntry(path) is { IsDirectory: true } entry)
            {
                return [(path, entry)];
            }

            warnings.Add(new PlanWarning(PlanWarningKind.LocateFailed, $"\"{locate.DisplayText}\" não devolveu uma pasta válida; a usar o caminho por defeito."));
        }

        var found = new List<(string, FsEntry)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var excludes = rule.Exclude
            .Select(e => EnvironmentExpander.Expand(e, _environment))
            .OfType<string>()
            .Select(e => new GlobPattern(e))
            .ToList();
        foreach (var pattern in rule.Paths)
        {
            var expanded = rule.IsManual || rule.LiteralPaths ? pattern : EnvironmentExpander.Expand(pattern, _environment);
            if (expanded is null)
            {
                continue;
            }

            foreach (var match in PathExpander.Expand(expanded, _reader))
            {
                if (rule.Target == TargetKind.Directory && !match.Entry.IsDirectory)
                {
                    continue;
                }

                if (excludes.Any(e => e.IsMatch(match.Path)))
                {
                    continue;
                }

                if (seen.Add(match.Path))
                {
                    found.Add(match);
                }
            }
        }

        return found;
    }

    private async Task<CleanupItem> MeasureAsync(string path, FsEntry entry, CancellationToken ct)
    {
        if (!entry.IsDirectory)
        {
            var identity = _identity.TryGet(path);
            var reclaimable = identity is { LinkCount: 1 } ? entry.Length : 0;
            return new CleanupItem(path, false, entry.Length, reclaimable, entry.LastWriteUtc, false, false, false);
        }

        var options = new ScanOptions { TopFilesPerDirectory = 0, LargeFileCollectionThreshold = long.MaxValue, DegreeOfParallelism = 2 };
        var scan = await _scanner.ScanAsync(path, options, null, ct).ConfigureAwait(false);
        var newest = scan.Root.LastWriteUtc > entry.LastWriteUtc ? scan.Root.LastWriteUtc : entry.LastWriteUtc;
        return new CleanupItem(path, true, scan.Root.ApparentBytes, scan.Root.ReclaimableBytes, newest, false, false, false);
    }

    private static void AddWarnings(Rule rule, CleanupMethod method, List<CleanupItem> items, int tooNew, List<PlanWarning> warnings)
    {
        var apparent = items.Sum(i => i.ApparentBytes);
        var reclaimable = items.Sum(i => i.ReclaimableBytes);
        if (items.Count == 0)
        {
            warnings.Add(new PlanWarning(PlanWarningKind.NothingFound, "Nada para limpar nesta categoria."));
        }

        if (apparent > 0 && reclaimable < apparent * 0.9)
        {
            warnings.Add(new PlanWarning(
                PlanWarningKind.SharedByHardlinks,
                $"{ByteFormatter.Format(apparent - reclaimable)} são partilhados por hardlinks (ex.: com venvs) ou não verificáveis, e não vão ser libertados."));
        }

        var recent = items.Count(i => i.IsRecent);
        if (recent > 0 && rule.Classification == Classification.Review)
        {
            warnings.Add(new PlanWarning(PlanWarningKind.RecentItems, $"{recent} item(ns) alterados nos últimos 7 dias: excluídos por defeito."));
        }

        if (tooNew > 0)
        {
            warnings.Add(new PlanWarning(PlanWarningKind.TooNewExcluded, $"{tooNew} item(ns) mais recentes do que o limite da regra foram ignorados."));
        }

        var large = items.Count(i => i.IsLarge);
        if (large > 0)
        {
            warnings.Add(new PlanWarning(PlanWarningKind.LargeItems, $"{large} item(ns) com mais de 10 GB: confirma-os um a um."));
        }

        if (rule.MayRequireAdmin && method != CleanupMethod.None)
        {
            warnings.Add(new PlanWarning(PlanWarningKind.MayRequireAdmin, "Alguns itens podem exigir permissões de administrador. Os que falharem são reportados."));
        }
    }
}
