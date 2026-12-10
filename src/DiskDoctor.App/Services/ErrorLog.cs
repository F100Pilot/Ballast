using System.Globalization;
using System.IO;
using System.Text.Json;

using DiskDoctor.Persistence;

namespace DiskDoctor.App.Services;

/// <summary>
/// Local log of unexpected errors (type, message, stack) for diagnosis. Never file contents (NFR-4), never
/// sent anywhere (NFR-3). Logging must never crash the app, so its own failures are swallowed.
/// </summary>
public static class ErrorLog
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly Lock Gate = new();

    public static void Write(Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        try
        {
            var dir = AppPaths.Resolve().LogsDirectory;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "app-errors.jsonl");
            var line = JsonSerializer.Serialize(new
            {
                ts = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                type = exception.GetType().FullName,
                message = exception.Message,
                stack = exception.StackTrace,
                version = DiskDoctorService.AppVersion,
            });
            lock (Gate)
            {
                if (File.Exists(file) && new FileInfo(file).Length > MaxBytes)
                {
                    File.Move(file, file + ".1", overwrite: true); // simple rotation keeps it small
                }

                File.AppendAllText(file, line + "\n");
            }
        }
#pragma warning disable CA1031 // the error logger must never throw
        catch
        {
        }
#pragma warning restore CA1031
    }
}
