using System.Diagnostics;
using System.IO.Compression;
using System.Text;

using DiskDoctor.Domain.Suggestions;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>
/// Lists archives without extracting (US-5.3): .zip natively (central directory only); .7z and .rar through 7-Zip
/// when it is installed in its standard folder. 7z.exe is never looked up on PATH (search-order hijacking) and runs
/// with fixed arguments, no shell and a timeout.
/// </summary>
public sealed class ArchiveLister : IArchiveLister
{
    private static readonly TimeSpan SevenZipTimeout = TimeSpan.FromSeconds(30);
    private readonly string? _sevenZip = FindSevenZip();

    public bool Supports(string fileName) =>
        fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
        || (_sevenZip is not null && (fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase)));

    public IReadOnlyList<ArchiveEntry>? List(string archivePath, CancellationToken cancellationToken)
    {
        try
        {
            return archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? ListZip(archivePath) : ListWithSevenZip(archivePath, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return null; // unreadable or unknown format: never marked
        }
    }

    private static List<ArchiveEntry> ListZip(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries
            .Select(e => new ArchiveEntry(e.FullName.Replace('/', '\\').TrimStart('\\').TrimEnd('\\'), e.Length, e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')))
            .ToList();
    }

    private IReadOnlyList<ArchiveEntry>? ListWithSevenZip(string path, CancellationToken cancellationToken)
    {
        if (_sevenZip is null)
        {
            return null;
        }

        var info = new ProcessStartInfo(_sevenZip)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true, // a password prompt reads stdin: closed input makes it fail instead of hang
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var argument in new[] { "l", "-slt", "-ba", "-sccUTF-8", "-p-", "--", path })
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        _ = process.StandardError.ReadToEndAsync(cancellationToken);
        if (!process.WaitForExit(SevenZipTimeout))
        {
            process.Kill(entireProcessTree: true);
            return null;
        }

        process.WaitForExit();
        return process.ExitCode == 0 && stdout.IsCompletedSuccessfully ? SevenZipListing.Parse(stdout.Result) : null;
    }

    private static string? FindSevenZip()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var root = Environment.GetFolderPath(folder);
            var candidate = root.Length == 0 ? null : Path.Combine(root, "7-Zip", "7z.exe");
            if (candidate is not null && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
