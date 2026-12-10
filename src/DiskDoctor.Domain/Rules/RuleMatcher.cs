using DiskDoctor.Domain.Common;

namespace DiskDoctor.Domain.Rules;

/// <summary>Matches paths against rules. On overlaps, PROTECTED wins, then REVIEW, then the most specific pattern.</summary>
public sealed class RuleMatcher
{
    private readonly List<(Rule Rule, GlobPattern Pattern)> _compiled = [];
    private readonly Dictionary<string, List<GlobPattern>> _excludes = new(StringComparer.Ordinal);

    public RuleMatcher(RuleSet rules, ISystemEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(environment);
        foreach (var rule in rules.Rules.Where(r => r.Enabled))
        {
            foreach (var path in rule.Paths)
            {
                var expanded = EnvironmentExpander.Expand(path, environment);
                if (expanded is not null)
                {
                    _compiled.Add((rule, new GlobPattern(expanded)));
                }
            }

            _excludes[rule.Id] = rule.Exclude
                .Select(e => EnvironmentExpander.Expand(e, environment))
                .OfType<string>()
                .Select(e => new GlobPattern(e))
                .ToList();
        }
    }

    /// <summary>True when the path is excluded by the rule's exclude list.</summary>
    public bool IsExcluded(Rule rule, string normalizedPath) =>
        _excludes.TryGetValue(rule.Id, out var patterns) && patterns.Any(p => p.IsMatch(normalizedPath));

    /// <summary>Expanded (env-resolved) patterns of a rule; unresolved variables are dropped.</summary>
    public IReadOnlyList<GlobPattern> PatternsOf(Rule rule) =>
        _compiled.Where(c => c.Rule.Id == rule.Id).Select(c => c.Pattern).ToList();

    /// <summary>Best rule whose pattern matches the path itself, honoring the rule's target kind.</summary>
    public Rule? Match(string normalizedPath, bool isDirectory) =>
        Best(_compiled.Where(c => TargetAccepts(c.Rule.Target, isDirectory) && c.Pattern.IsMatch(normalizedPath) && !IsExcluded(c.Rule, normalizedPath)));

    /// <summary>
    /// Rule for a directory in the size tree: an exact match, or the rule whose items live directly in it
    /// (e.g. "%TEMP%\*" labels the Temp folder).
    /// </summary>
    public Rule? MatchForTree(string normalizedDirectory) =>
        Match(normalizedDirectory, isDirectory: true)
        ?? Best(_compiled.Where(c => c.Pattern.ContainerPath is { } container && WinPath.AreSame(container, normalizedDirectory)));

    private static bool TargetAccepts(TargetKind target, bool isDirectory) => target switch
    {
        TargetKind.Directory => isDirectory,
        TargetKind.Files => !isDirectory,
        _ => true,
    };

    private static Rule? Best(IEnumerable<(Rule Rule, GlobPattern Pattern)> candidates) =>
        candidates
            .OrderByDescending(c => c.Rule.Classification)
            .ThenByDescending(c => c.Pattern.LiteralPrefixLength)
            .Select(c => c.Rule)
            .FirstOrDefault();
}
