using System.Diagnostics;
using System.Text;

using DiskDoctor.Domain.Cleanup;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>
/// Runs allow-listed commands without a shell (ADR-0002). Executables are resolved on PATH only
/// (never the current directory). Arguments are fixed by the compiled catalog.
/// </summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    public string? ResolveExecutable(string executable)
    {
        ArgumentException.ThrowIfNullOrEmpty(executable);
        if (executable.Contains('\\', StringComparison.Ordinal) || executable.Contains('/', StringComparison.Ordinal))
        {
            return null; // only bare names from the allow-list
        }

        var extensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD")
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(e => e.Equals(".EXE", StringComparison.OrdinalIgnoreCase) || e.Equals(".CMD", StringComparison.OrdinalIgnoreCase) || e.Equals(".BAT", StringComparison.OrdinalIgnoreCase) || e.Equals(".COM", StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim().Trim('"');
            if (trimmed.Length == 0 || !Path.IsPathFullyQualified(trimmed))
            {
                continue; // ignore relative PATH entries (search-order hijacking)
            }

            foreach (var ext in extensions)
            {
                var candidate = Path.Combine(trimmed, executable + ext.ToLowerInvariant());
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        return null;
    }

    public async Task<CommandResult> RunAsync(string resolvedExecutable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var info = new ProcessStartInfo(resolvedExecutable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var arg in arguments)
        {
            info.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = info };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { lock (stdout) { stdout.AppendLine(e.Data); } } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { lock (stderr) { stderr.AppendLine(e.Data); } } };
        process.Start();
        process.StandardInput.Close(); // never wait for interactive input
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true); // our own child only
            }
            catch (InvalidOperationException)
            {
            }

            return new CommandResult(-1, stdout.ToString(), stderr.ToString(), TimedOut: !cancellationToken.IsCancellationRequested);
        }

        process.WaitForExit(); // flush async readers
        return new CommandResult(process.ExitCode, stdout.ToString(), stderr.ToString(), false);
    }
}
