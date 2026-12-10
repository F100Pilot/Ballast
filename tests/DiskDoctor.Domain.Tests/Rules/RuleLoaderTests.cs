using DiskDoctor.Domain.Rules;

namespace DiskDoctor.Domain.Tests.Rules;

public sealed class RuleLoaderTests
{
    private const string ValidRule = """
        { "id": "dev.x.cache", "name": "X", "group": "devCache", "classification": "SAFE",
          "explanation": "e", "regeneration": "r", "locate": { "paths": ["%LOCALAPPDATA%\\x"] },
          "target": "directory", "cleanup": { "method": "recycle" } }
        """;

    private static string File(params string[] rules) =>
        $$"""{ "schemaVersion": 1, "rulesVersion": "1.2.3", "rules": [{{string.Join(",", rules)}}] }""";

    [Fact]
    [Trait("Story", "US-5.1")]
    public void Embedded_rules_load_and_cover_the_initial_catalog()
    {
        var rules = RuleLoader.LoadEmbedded();

        Assert.Contains(rules.Rules, r => r.Id == "dev.uv.cache" && r.Classification == Classification.Safe && r.Method == CleanupMethod.Command);
        Assert.Contains(rules.Rules, r => r.Id == "os.windows" && r.Classification == Classification.Protected);
        Assert.Contains(rules.Rules, r => r.Id == "user.downloads.old" && r.Classification == Classification.Review);
        Assert.All(rules.Rules, r => Assert.False(string.IsNullOrWhiteSpace(r.Explanation)));
    }

    [Fact]
    public void Valid_file_parses()
    {
        var result = RuleLoader.Parse(File(ValidRule));

        Assert.True(result.IsValid);
        var rule = Assert.Single(result.RuleSet!.Rules);
        Assert.Equal(UsageGroup.DevCache, rule.Group);
        Assert.Equal("1.2.3", result.RuleSet.RulesVersion);
    }

    [Theory]
    [InlineData("\"classification\": \"SAFE\"", "\"classification\": \"MAYBE\"")]
    [InlineData("\"group\": \"devCache\"", "\"group\": \"free\"")]
    [InlineData("\"id\": \"dev.x.cache\"", "\"id\": \"Bad Id\"")]
    [InlineData("\"method\": \"recycle\"", "\"method\": \"command\", \"commandId\": \"rm.rf\"")]
    [InlineData("\"method\": \"recycle\"", "\"method\": \"recycle\", \"commandId\": \"uv.cache-clean\"")]
    [InlineData("\"paths\": [\"%LOCALAPPDATA%\\\\x\"]", "\"paths\": []")]
    [InlineData("\"paths\": [\"%LOCALAPPDATA%\\\\x\"]", "\"paths\": [\"**\\\\x\"]")]
    [InlineData("\"target\": \"directory\"", "\"target\": \"everything\"")]
    [Trait("Story", "US-5.1")]
    public void Invalid_rule_rejects_the_whole_file(string from, string to)
    {
        var result = RuleLoader.Parse(File(ValidRule, ValidRule.Replace(from, to, StringComparison.Ordinal).Replace("dev.x.cache", "dev.y.cache", StringComparison.Ordinal)));

        Assert.False(result.IsValid);
        Assert.Null(result.RuleSet);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Protected_rule_with_cleanup_is_rejected()
    {
        var rule = ValidRule.Replace("\"SAFE\"", "\"PROTECTED\"", StringComparison.Ordinal);

        Assert.False(RuleLoader.Parse(File(rule)).IsValid);
    }

    [Fact]
    public void Duplicate_ids_are_rejected() => Assert.False(RuleLoader.Parse(File(ValidRule, ValidRule)).IsValid);

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "schemaVersion": 2, "rulesVersion": "1.0.0", "rules": [] }""")]
    [InlineData("""{ "schemaVersion": 1, "rulesVersion": "v1", "rules": [] }""")]
    [InlineData("null")]
    public void Malformed_files_are_rejected(string json) => Assert.False(RuleLoader.Parse(json).IsValid);

    [Fact]
    [Trait("Threat", "T2")]
    public void Allow_list_never_contains_lock_bypassing_uv_force()
    {
        Assert.DoesNotContain(CommandCatalog.All, c => c.Executable == "uv" && c.Arguments.Contains("--force"));
        Assert.Null(CommandCatalog.Find("uv.cache-clean-force"));
    }

    [Fact]
    public void Local_rules_override_by_id_and_are_marked()
    {
        var embedded = RuleLoader.Parse(File(ValidRule)).RuleSet!;
        var local = RuleLoader.Parse(File(ValidRule.Replace("\"name\": \"X\"", "\"name\": \"Local\"", StringComparison.Ordinal)), isLocal: true).RuleSet!;

        var merged = embedded.MergeWith(local);

        var rule = Assert.Single(merged.Rules);
        Assert.Equal("Local", rule.Name);
        Assert.True(rule.IsLocal);
    }
}
