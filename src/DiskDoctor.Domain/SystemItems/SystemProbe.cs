using System.Text.RegularExpressions;

namespace DiskDoctor.Domain.SystemItems;

/// <summary>Raw result of one fixed command run by the elevated helper (ADR-0007). Untrusted text.</summary>
public sealed record ProbeOutput(string CommandId, int ExitCode, string StdOut, string StdErr, bool TimedOut);

public enum ProbeStatus
{
    Completed,
    Declined,
    Failed,
    Unavailable,
}

public sealed record SystemProbeResult(ProbeStatus Status, IReadOnlyList<ProbeOutput> Outputs, string? Message = null);

/// <summary>Port: runs the elevated probe (real: UAC + helper process; demo: canned output).</summary>
public interface ISystemProbe
{
    Task<SystemProbeResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The only commands the elevated helper may run (US-8.1, threat T1): measurement, never changes.
/// Absolute paths under %WINDIR%\System32, fixed arguments, no shell.
/// </summary>
public sealed record ProbeCommand(string Id, string Executable, IReadOnlyList<string> Arguments, TimeSpan Timeout)
{
    public const string ShadowStorageId = "vssadmin.shadowstorage";
    public const string ComponentStoreId = "dism.analyzecomponentstore";

    public static IReadOnlyList<ProbeCommand> All(string windowsDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(windowsDirectory);
        // Built with '\' explicitly: these are Windows paths whatever OS the domain is tested on.
        var system32 = windowsDirectory.TrimEnd('\\') + @"\System32\";
        return
        [
            new(ShadowStorageId, system32 + "vssadmin.exe", ["list", "shadowstorage"], TimeSpan.FromMinutes(1)),
            new(ComponentStoreId, system32 + "Dism.exe", ["/Online", "/Cleanup-Image", "/AnalyzeComponentStore"], TimeSpan.FromMinutes(10)),
        ];
    }
}

/// <summary>Validates the helper's command line: exactly <c>--elevated-probe DiskDoctor-probe-&lt;32 hex&gt;</c>.</summary>
public static partial class ElevatedProbeArguments
{
    public const string Switch = "--elevated-probe";
    public const string PipePrefix = "DiskDoctor-probe-";

    public static string NewPipeName() => PipePrefix + Guid.NewGuid().ToString("N");

    public static bool IsProbeInvocation(IReadOnlyList<string> args) =>
        args.Count > 0 && string.Equals(args[0], Switch, StringComparison.Ordinal);

    public static bool TryParse(IReadOnlyList<string> args, out string pipeName)
    {
        ArgumentNullException.ThrowIfNull(args);
        pipeName = string.Empty;
        if (args.Count != 2 || !string.Equals(args[0], Switch, StringComparison.Ordinal) || !PipeName().IsMatch(args[1]))
        {
            return false;
        }

        pipeName = args[1];
        return true;
    }

    [GeneratedRegex("^DiskDoctor-probe-[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex PipeName();
}
