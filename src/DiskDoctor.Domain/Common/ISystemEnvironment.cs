namespace DiskDoctor.Domain.Common;

/// <summary>Port for environment-dependent values (env vars, drives).</summary>
public interface ISystemEnvironment
{
    string? GetVariable(string name);

    /// <summary>Fixed drive roots, e.g. "C:\".</summary>
    IReadOnlyList<string> FixedDriveRoots { get; }
}

public static class EnvironmentExpander
{
    /// <summary>Expands %VAR% tokens. Returns null when a variable is undefined (the pattern is then unusable).</summary>
    public static string? Expand(string pattern, ISystemEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(environment);

        var result = new System.Text.StringBuilder(pattern.Length + 32);
        var i = 0;
        while (i < pattern.Length)
        {
            var start = pattern.IndexOf('%', i);
            if (start < 0)
            {
                result.Append(pattern, i, pattern.Length - i);
                break;
            }

            var end = pattern.IndexOf('%', start + 1);
            if (end < 0)
            {
                return null; // unbalanced
            }

            result.Append(pattern, i, start - i);
            var name = pattern[(start + 1)..end];
            var value = environment.GetVariable(name);
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            result.Append(value);
            i = end + 1;
        }

        return result.ToString();
    }
}
