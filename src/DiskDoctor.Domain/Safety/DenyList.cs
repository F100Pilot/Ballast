using DiskDoctor.Domain.Common;

namespace DiskDoctor.Domain.Safety;

public enum DenyKind
{
    /// <summary>Denies the path, anything inside it and any ancestor of it.</summary>
    Subtree,

    /// <summary>Denies the path and any ancestor of it; cleaning inside it is allowed.</summary>
    Node,
}

public sealed record DenyEntry(string Path, DenyKind Kind, string Reason);

public sealed record DenyDecision(bool IsDenied, DenyEntry? Entry, string? Reason)
{
    public static DenyDecision Allowed { get; } = new(false, null, null);
}

/// <summary>
/// Fixed, compiled deny-list (architecture.md §7). It is not configurable: no rule, setting or
/// user choice can override it. Inputs that cannot be normalized are denied (fail closed).
/// </summary>
public sealed class DenyList
{
    private readonly List<DenyEntry> _entries;

    public DenyList(IEnumerable<DenyEntry> entries)
    {
        _entries = entries
            .Select(e => WinPath.Normalize(e.Path) is { } p ? e with { Path = p } : null)
            .OfType<DenyEntry>()
            .ToList();
    }

    public IReadOnlyList<DenyEntry> Entries => _entries;

    public static DenyList CreateDefault(ISystemEnvironment environment, string appDataDirectory)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var entries = new List<DenyEntry>();

        void Add(string? path, DenyKind kind, string reason)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                entries.Add(new DenyEntry(path, kind, reason));
            }
        }

        string? Var(string name) => environment.GetVariable(name);
        string? Under(string? root, string child) => root is null ? null : WinPath.Combine(root, child);

        const string System = "Pasta do sistema";
        Add(Var("WINDIR") ?? Var("SystemRoot"), DenyKind.Subtree, System);
        Add(Var("ProgramFiles"), DenyKind.Subtree, "Programas instalados");
        Add(Var("ProgramFiles(x86)"), DenyKind.Subtree, "Programas instalados");
        Add(Var("ProgramW6432"), DenyKind.Subtree, "Programas instalados");
        Add(Under(Var("ProgramData"), @"Microsoft\Windows"), DenyKind.Subtree, System);
        Add(Var("ProgramData"), DenyKind.Node, "Dados de aplicações");
        Add(Under(Var("ProgramData"), "Microsoft"), DenyKind.Node, System);
        Add(appDataDirectory, DenyKind.Subtree, "Dados do DiskDoctor");

        foreach (var root in environment.FixedDriveRoots)
        {
            Add(root, DenyKind.Node, "Raiz de unidade");
            Add(WinPath.Combine(root, "Boot"), DenyKind.Subtree, System);
            Add(WinPath.Combine(root, "Recovery"), DenyKind.Subtree, System);
            Add(WinPath.Combine(root, "System Volume Information"), DenyKind.Subtree, System);
            Add(WinPath.Combine(root, "$Recycle.Bin"), DenyKind.Subtree, "Reciclagem");
            Add(WinPath.Combine(root, "pagefile.sys"), DenyKind.Subtree, "Ficheiro de paginação");
            Add(WinPath.Combine(root, "hiberfil.sys"), DenyKind.Subtree, "Ficheiro de hibernação");
            Add(WinPath.Combine(root, "swapfile.sys"), DenyKind.Subtree, "Ficheiro de paginação");
            Add(WinPath.Combine(root, "Users"), DenyKind.Node, "Pasta de perfis");
        }

        var profile = Var("USERPROFILE");
        Add(profile, DenyKind.Node, "Perfil do utilizador");
        foreach (var folder in new[] { "Documents", "Desktop", "Pictures", "Videos", "Music", "Downloads", "AppData", @"AppData\Local", @"AppData\Roaming", @"AppData\LocalLow", "OneDrive" })
        {
            Add(Under(profile, folder), DenyKind.Node, "Pasta pessoal");
        }

        Add(Var("OneDrive"), DenyKind.Node, "Raiz do OneDrive");
        Add(Var("TEMP"), DenyKind.Node, "Pasta temporária (só o conteúdo pode ser limpo)");
        return new DenyList(entries);
    }

    /// <summary>Checks one or more spellings of the same item (e.g. requested and canonical paths).</summary>
    public DenyDecision Check(params string?[] paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Length == 0)
        {
            return new DenyDecision(true, null, "Caminho vazio");
        }

        foreach (var raw in paths)
        {
            var path = WinPath.Normalize(raw);
            if (path is null)
            {
                return new DenyDecision(true, null, "Caminho inválido ou relativo");
            }

            if (!LooksLikeLongName(path))
            {
                // 8.3 short names (e.g. PROGRA~1) must be expanded by the canonicalizer before checking.
                return new DenyDecision(true, null, "Nome curto 8.3 não resolvido");
            }

            foreach (var entry in _entries)
            {
                var isSameOrAncestor = WinPath.IsSameOrUnder(entry.Path, path);
                var isInside = WinPath.IsSameOrUnder(path, entry.Path);
                if (isSameOrAncestor || (entry.Kind == DenyKind.Subtree && isInside))
                {
                    return new DenyDecision(true, entry, entry.Reason);
                }
            }
        }

        return DenyDecision.Allowed;
    }

    private static bool LooksLikeLongName(string path) =>
        !path.Split('\\').Any(segment => segment.Length is > 2 and <= 12 && segment.Contains('~', StringComparison.Ordinal)
            && System.Text.RegularExpressions.Regex.IsMatch(segment, @"~\d", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)));
}
