using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiskDoctor.Domain.Rules;

public sealed record RuleLoadResult(RuleSet? RuleSet, IReadOnlyList<string> Errors)
{
    public bool IsValid => RuleSet is not null && Errors.Count == 0;
}

/// <summary>
/// Parses and validates the declarative rules file (ADR-0002). A file with any error is rejected
/// entirely: no partial loading.
/// </summary>
public static partial class RuleLoader
{
    public const string EmbeddedResourceName = "DiskDoctor.Rules.rules.v1.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = false,
    };

    public static RuleSet LoadEmbedded()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException("Embedded rules are missing.");
        using var reader = new StreamReader(stream);
        var result = Parse(reader.ReadToEnd());
        return result.IsValid
            ? result.RuleSet!
            : throw new InvalidOperationException("Embedded rules are invalid: " + string.Join("; ", result.Errors));
    }

    public static RuleLoadResult Parse(string json, bool isLocal = false)
    {
        RulesFileDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<RulesFileDto>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return new RuleLoadResult(null, [$"JSON inválido: {ex.Message}"]);
        }

        if (dto is null)
        {
            return new RuleLoadResult(null, ["Ficheiro de regras vazio."]);
        }

        var errors = new List<string>();
        if (dto.SchemaVersion != 1)
        {
            errors.Add($"schemaVersion {dto.SchemaVersion} não suportada (esperado: 1).");
        }

        if (dto.RulesVersion is null || !VersionRegex().IsMatch(dto.RulesVersion))
        {
            errors.Add("rulesVersion tem de ter o formato X.Y.Z.");
        }

        var rules = new List<Rule>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (r, index) in (dto.Rules ?? []).Select((r, i) => (r, i)))
        {
            var where = $"regra #{index + 1} ({r.Id ?? "sem id"})";
            var rule = ValidateRule(r, where, errors, isLocal);
            if (rule is null)
            {
                continue;
            }

            if (!ids.Add(rule.Id))
            {
                errors.Add($"{where}: id duplicado.");
                continue;
            }

            rules.Add(rule);
        }

        return errors.Count == 0
            ? new RuleLoadResult(new RuleSet(dto.RulesVersion!, rules), errors)
            : new RuleLoadResult(null, errors);
    }

    private static Rule? ValidateRule(RuleDto r, string where, List<string> errors, bool isLocal)
    {
        var start = errors.Count;
        void Require(bool condition, string message)
        {
            if (!condition)
            {
                errors.Add($"{where}: {message}");
            }
        }

        Require(r.Id is not null && IdRegex().IsMatch(r.Id), "id inválido (ex.: dev.uv.cache).");
        Require(!string.IsNullOrWhiteSpace(r.Name), "name obrigatório.");
        Require(!string.IsNullOrWhiteSpace(r.Explanation), "explanation obrigatória.");
        Require(!string.IsNullOrWhiteSpace(r.Regeneration), "regeneration obrigatória.");
        var classification = ParseClassification(r.Classification);
        Require(classification is not null, "classification tem de ser SAFE, REVIEW ou PROTECTED.");
        var group = ParseEnum<UsageGroup>(r.Group);
        Require(group is not null and not UsageGroup.Free and not UsageGroup.Unaccounted, "group inválido.");
        var target = ParseEnum<TargetKind>(r.Target);
        Require(target is not null, "target tem de ser directory, entries ou files.");
        Require(r.MinAgeHours is null or >= 0, "minAgeHours não pode ser negativo.");

        var paths = r.Locate?.Paths ?? [];
        Require(paths.Count > 0 && paths.All(p => !string.IsNullOrWhiteSpace(p)), "locate.paths tem de ter pelo menos um caminho.");
        if (r.Locate?.CommandId is { } locateId)
        {
            Require(CommandCatalog.Find(locateId) is { Kind: CommandKind.Locate }, $"locate.commandId '{locateId}' não existe na allow-list.");
        }

        var method = ParseEnum<CleanupMethod>(r.Cleanup?.Method);
        Require(method is not null, "cleanup.method tem de ser none, recycle ou command.");
        var fallback = r.Cleanup?.Fallback is null ? CleanupMethod.None : ParseEnum<CleanupMethod>(r.Cleanup.Fallback);
        Require(fallback is CleanupMethod.None or CleanupMethod.Recycle, "cleanup.fallback tem de ser none ou recycle.");
        if (method == CleanupMethod.Command)
        {
            Require(CommandCatalog.Find(r.Cleanup?.CommandId) is { Kind: CommandKind.Clean }, $"cleanup.commandId '{r.Cleanup?.CommandId}' não existe na allow-list.");
        }
        else
        {
            Require(r.Cleanup?.CommandId is null, "cleanup.commandId só é permitido com method=command.");
        }

        if (classification == Rules.Classification.Protected)
        {
            Require(method == CleanupMethod.None, "regras PROTECTED têm de ter cleanup.method=none.");
        }

        if (method is not null and not CleanupMethod.None)
        {
            Require(paths.All(p => !p.Contains("**", StringComparison.Ordinal)), "'**' só é permitido em regras sem limpeza.");
        }

        if (errors.Count > start)
        {
            return null;
        }

        return new Rule
        {
            Id = r.Id!,
            Name = r.Name!,
            Group = group!.Value,
            Classification = classification!.Value,
            Enabled = r.Enabled ?? true,
            Explanation = r.Explanation!,
            Regeneration = r.Regeneration!,
            RegenerationCost = r.RegenerationCost,
            Notes = r.Notes,
            Advice = r.Advice,
            MayRequireAdmin = r.MayRequireAdmin ?? false,
            MinAgeHours = r.MinAgeHours ?? 0,
            Paths = paths,
            LocateCommandId = r.Locate?.CommandId,
            Exclude = r.Locate?.Exclude ?? [],
            Target = target!.Value,
            Method = method!.Value,
            CleanupCommandId = r.Cleanup?.CommandId,
            FallbackMethod = fallback ?? CleanupMethod.None,
            IsLocal = isLocal,
        };
    }

    private static Classification? ParseClassification(string? value) => value switch
    {
        "SAFE" => Rules.Classification.Safe,
        "REVIEW" => Rules.Classification.Review,
        "PROTECTED" => Rules.Classification.Protected,
        _ => null,
    };

    private static T? ParseEnum<T>(string? value)
        where T : struct, Enum =>
        value is not null && char.IsLower(value[0]) && Enum.TryParse<T>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : null;

    [GeneratedRegex(@"^[a-z0-9]+(\.[a-z0-9-]+)+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IdRegex();

    [GeneratedRegex(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VersionRegex();

    private sealed class RulesFileDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("$schema")]
        public string? Schema { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("rulesVersion")]
        public string? RulesVersion { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("rules")]
        public List<RuleDto>? Rules { get; set; }
    }

    private sealed class RuleDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("id")]
        public string? Id { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("name")]
        public string? Name { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("group")]
        public string? Group { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("classification")]
        public string? Classification { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("enabled")]
        public bool? Enabled { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("explanation")]
        public string? Explanation { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("regeneration")]
        public string? Regeneration { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("regenerationCost")]
        public string? RegenerationCost { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("notes")]
        public string? Notes { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("advice")]
        public string? Advice { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("mayRequireAdmin")]
        public bool? MayRequireAdmin { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("minAgeHours")]
        public int? MinAgeHours { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("target")]
        public string? Target { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("locate")]
        public LocateDto? Locate { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("cleanup")]
        public CleanupDto? Cleanup { get; set; }
    }

    private sealed class LocateDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("commandId")]
        public string? CommandId { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("paths")]
        public List<string>? Paths { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("exclude")]
        public List<string>? Exclude { get; set; }
    }

    private sealed class CleanupDto
    {
        [System.Text.Json.Serialization.JsonPropertyName("method")]
        public string? Method { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("commandId")]
        public string? CommandId { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("fallback")]
        public string? Fallback { get; set; }
    }
}
