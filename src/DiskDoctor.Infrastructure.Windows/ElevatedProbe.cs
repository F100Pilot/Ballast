using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

using DiskDoctor.Domain.SystemItems;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>
/// Main (non-elevated) side of ADR-0007: creates a randomly named pipe that only this user and Administrators can open,
/// starts this same executable elevated with <c>--elevated-probe &lt;pipe&gt;</c> (UAC) and reads back the raw results.
/// </summary>
public sealed class ElevatedSystemProbe(string executablePath) : ISystemProbe
{
    internal const int MaxResultBytes = 4 * 1024 * 1024;
    private const int ErrorCancelled = 1223; // ERROR_CANCELLED: the user said no to UAC
    private static readonly TimeSpan Overall = TimeSpan.FromMinutes(12);

    public async Task<SystemProbeResult> RunAsync(CancellationToken cancellationToken)
    {
        var pipeName = ElevatedProbeArguments.NewPipeName();
        using var server = CreateServer(pipeName);
        Process? helper;
        try
        {
            var info = new ProcessStartInfo(executablePath)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            info.ArgumentList.Add(ElevatedProbeArguments.Switch);
            info.ArgumentList.Add(pipeName);
            helper = Process.Start(info);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return new SystemProbeResult(ProbeStatus.Declined, [], "Elevação recusada.");
        }
        catch (Win32Exception ex)
        {
            return new SystemProbeResult(ProbeStatus.Failed, [], ex.Message);
        }

        using (helper)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(Overall);
            try
            {
                var connected = server.WaitForConnectionAsync(timeout.Token);
                var exited = helper?.WaitForExitAsync(timeout.Token) ?? Task.Delay(Timeout.Infinite, timeout.Token);
                if (await Task.WhenAny(connected, exited).ConfigureAwait(false) != connected)
                {
                    return new SystemProbeResult(ProbeStatus.Failed, [], "O processo auxiliar terminou sem responder.");
                }

                await connected.ConfigureAwait(false);
                var bytes = await ReadLimitedAsync(server, timeout.Token).ConfigureAwait(false);
                var outputs = JsonSerializer.Deserialize<List<ProbeOutput>>(bytes);
                return outputs is null
                    ? new SystemProbeResult(ProbeStatus.Failed, [], "Resposta vazia do processo auxiliar.")
                    : new SystemProbeResult(ProbeStatus.Completed, outputs);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new SystemProbeResult(ProbeStatus.Failed, [], "Tempo esgotado à espera do processo auxiliar.");
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
            {
                return new SystemProbeResult(ProbeStatus.Failed, [], ex.Message);
            }
        }
    }

    /// <summary>Pipe ACL (threat T1): the current user, plus Administrators for over-the-shoulder elevation by another admin account.</summary>
    private static NamedPipeServerStream CreateServer(string pipeName)
    {
        var security = new PipeSecurity();
        using var identity = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxResultBytes)
            {
                throw new InvalidDataException("Resposta demasiado grande do processo auxiliar.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}

/// <summary>
/// Elevated side of ADR-0007. Runs only the fixed measurement commands from <see cref="ProbeCommand.All"/>,
/// without a shell, and sends their raw output through the pipe. Reads no configuration and writes no files.
/// </summary>
public static class ElevatedProbeHost
{
    internal const int MaxOutputChars = 512 * 1024;

    public static int Run(IReadOnlyList<string> args)
    {
        if (!ElevatedProbeArguments.TryParse(args, out var pipeName))
        {
            return 64; // anything but the exact expected arguments is refused
        }

        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            pipe.Connect(TimeSpan.FromSeconds(15));
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var outputs = ProbeCommand.All(windows).Select(RunOne).ToList();
            JsonSerializer.Serialize(pipe, outputs);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    private static ProbeOutput RunOne(ProbeCommand command)
    {
        var encoding = ConsoleEncoding();
        var info = new ProcessStartInfo(command.Executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
            WorkingDirectory = Path.GetDirectoryName(command.Executable)!,
        };
        foreach (var argument in command.Arguments)
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(info)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(command.Timeout))
            {
                process.Kill(entireProcessTree: true);
                return new ProbeOutput(command.Id, -1, Cap(stdout), Cap(stderr), TimedOut: true);
            }

            process.WaitForExit(); // flush redirected streams
            return new ProbeOutput(command.Id, process.ExitCode, Cap(stdout), Cap(stderr), TimedOut: false);
        }
        catch (Win32Exception ex)
        {
            return new ProbeOutput(command.Id, -1, string.Empty, ex.Message, TimedOut: false);
        }
    }

    private static string Cap(Task<string> text)
    {
        var value = text.IsCompletedSuccessfully ? text.Result : string.Empty;
        return value.Length <= MaxOutputChars ? value : value[..MaxOutputChars];
    }

    /// <summary>vssadmin and DISM write in the console (OEM) code page, e.g. 850 on Portuguese Windows.</summary>
    private static Encoding ConsoleEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.UTF8;
        }
    }
}
