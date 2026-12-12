namespace DiskDoctor.Domain.Rules;

public enum Classification
{
    Safe,
    Review,
    Protected,
}

/// <summary>Groups used by the disk composition charts.</summary>
public enum UsageGroup
{
    System,
    Apps,
    Personal,
    DevCache,
    Temp,
    VirtualMachines,
    Other,
    Unaccounted,
    Free,
}

/// <summary>What a rule's paths designate.</summary>
public enum TargetKind
{
    /// <summary>The matched directory as a whole (its contents are cleaned).</summary>
    Directory,

    /// <summary>Each matched file or directory is an item.</summary>
    Entries,

    /// <summary>Each matched file is an item.</summary>
    Files,
}

public enum CleanupMethod
{
    None,
    Recycle,
    Command,
}

public sealed record Rule
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required UsageGroup Group { get; init; }

    public required Classification Classification { get; init; }

    public bool Enabled { get; init; } = true;

    public required string Explanation { get; init; }

    public required string Regeneration { get; init; }

    public string? RegenerationCost { get; init; }

    public string? Notes { get; init; }

    public string? Advice { get; init; }

    public bool MayRequireAdmin { get; init; }

    public int MinAgeHours { get; init; }

    public required IReadOnlyList<string> Paths { get; init; }

    public string? LocateCommandId { get; init; }

    /// <summary>Paths (env-expanded globs) never considered by this rule, e.g. the Public profile.</summary>
    public IReadOnlyList<string> Exclude { get; init; } = [];

    public required TargetKind Target { get; init; }

    public required CleanupMethod Method { get; init; }

    public string? CleanupCommandId { get; init; }

    public CleanupMethod FallbackMethod { get; init; } = CleanupMethod.None;

    /// <summary>
    /// A one-off rule built from items the user picked in Análise / Ficheiros grandes. Its paths are literal
    /// (no %VAR% expansion) and its items start selected, since the user chose them; every other safety step
    /// (deny-list, links, locks, confirmation) still applies.
    /// </summary>
    public bool IsManual { get; init; }

    /// <summary>Paths are exact file paths found by a detector (no %VAR% expansion); unlike manual rules, nothing starts selected.</summary>
    public bool LiteralPaths { get; init; }

    /// <summary>True when the rule comes from the user's local override file.</summary>
    public bool IsLocal { get; init; }

    public bool IsActionable => Enabled && Classification != Classification.Protected && Method != CleanupMethod.None;
}

public static class ManualSelection
{
    public const string RuleId = "manual.selection";

    public static Rule Create(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var name = paths.Count == 1 ? "Seleção: " + Common.WinPath.GetName(paths[0]) : $"Seleção manual ({paths.Count} itens)";
        return new Rule
        {
            Id = RuleId,
            Name = name,
            Group = UsageGroup.Other,
            Classification = Classification.Review,
            IsManual = true,
            Explanation = "Itens escolhidos por ti na Análise ou em Ficheiros grandes.",
            Regeneration = "Não é regenerável: vão para a Reciclagem e podem ser restaurados de lá.",
            Paths = paths,
            Target = TargetKind.Entries,
            Method = CleanupMethod.Recycle,
        };
    }
}

public sealed record RuleSet(string RulesVersion, IReadOnlyList<Rule> Rules)
{
    public static RuleSet Empty { get; } = new("0.0.0", []);

    public Rule? Find(string id) => Rules.FirstOrDefault(r => r.Id == id);

    /// <summary>Local rules add to or replace embedded rules by id.</summary>
    public RuleSet MergeWith(RuleSet local)
    {
        ArgumentNullException.ThrowIfNull(local);
        var byId = Rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        foreach (var rule in local.Rules)
        {
            byId[rule.Id] = rule with { IsLocal = true };
        }

        var order = Rules.Select(r => r.Id).Concat(local.Rules.Select(r => r.Id)).Distinct(StringComparer.Ordinal);
        return new RuleSet($"{RulesVersion}+local.{local.RulesVersion}", order.Select(id => byId[id]).ToList());
    }
}
