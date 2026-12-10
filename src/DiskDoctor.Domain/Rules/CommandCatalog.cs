namespace DiskDoctor.Domain.Rules;

public enum CommandKind
{
    /// <summary>Prints a cache location on stdout.</summary>
    Locate,

    /// <summary>Official cleanup command.</summary>
    Clean,
}

/// <summary>A fixed command line from the compiled allow-list (ADR-0002). Never built from user or file input.</summary>
public sealed record CommandSpec(string Id, CommandKind Kind, string Executable, IReadOnlyList<string> Arguments)
{
    public string DisplayText => Executable + " " + string.Join(' ', Arguments);
}

/// <summary>
/// Compiled allow-list of external commands. Rules may only reference these by id.
/// Lock-bypassing options (e.g. "uv cache clean --force") are deliberately absent.
/// </summary>
public static class CommandCatalog
{
    private static readonly Dictionary<string, CommandSpec> Commands = new CommandSpec[]
    {
        new("uv.cache-dir", CommandKind.Locate, "uv", ["cache", "dir"]),
        new("uv.cache-clean", CommandKind.Clean, "uv", ["cache", "clean"]),
        new("pip.cache-dir", CommandKind.Locate, "pip", ["cache", "dir"]),
        new("pip.cache-purge", CommandKind.Clean, "pip", ["cache", "purge"]),
        new("npm.cache-dir", CommandKind.Locate, "npm", ["config", "get", "cache"]),
        new("npm.cache-clean", CommandKind.Clean, "npm", ["cache", "clean", "--force"]),
        new("dotnet.nuget-locals-clear", CommandKind.Clean, "dotnet", ["nuget", "locals", "all", "--clear"]),
    }.ToDictionary(c => c.Id, StringComparer.Ordinal);

    public static IReadOnlyCollection<CommandSpec> All => Commands.Values;

    public static CommandSpec? Find(string? id) => id is not null && Commands.TryGetValue(id, out var spec) ? spec : null;
}
