using System.Collections.Concurrent;
using System.Globalization;

using DiskDoctor.Domain.Common;
using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.Domain.Suggestions;

/// <summary>One entry listed inside an archive. RelativePath uses '\' and never starts with a separator.</summary>
public sealed record ArchiveEntry(string RelativePath, long Size, bool IsDirectory);

/// <summary>Port: lists an archive without extracting it. Returns null when the format or the file cannot be read.</summary>
public interface IArchiveLister
{
    bool Supports(string fileName);

    IReadOnlyList<ArchiveEntry>? List(string archivePath, CancellationToken cancellationToken);
}

/// <summary>
/// US-5.3: an archive "X.zip/.7z/.rar" whose every listed file already exists, with the same relative path and size,
/// in the sibling folder "X\" (or directly next to it, when the archive has "X/" as its single top folder).
/// Such archives are offered as REVIEW, never SAFE: the archive may be the only copy someone keeps on purpose.
/// </summary>
public sealed class ExtractedArchiveDetector(IArchiveLister lister, IDirectoryReader reader)
{
    public const string RuleId = "archive.extracted";

    /// <summary>Below this, the space is not worth a suggestion (and listing small archives costs I/O for nothing).</summary>
    public const long MinimumArchiveBytes = 10L * 1024 * 1024;

    /// <summary>Bounds the work per archive; bigger listings are skipped (not marked).</summary>
    public const int MaxEntries = 20_000;

    private readonly ConcurrentDictionary<(string Path, long Size, DateTime Modified), bool> _cache = new();

    public IReadOnlyList<FileItem> Find(ScanResult scan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scan);
        var found = new List<FileItem>();
        var stack = new Stack<ScanNode>();
        stack.Push(scan.Root);
        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = stack.Pop();
            foreach (var child in node.Children)
            {
                stack.Push(child);
            }

            foreach (var file in node.TopFiles)
            {
                if (file.Size < MinimumArchiveBytes || !lister.Supports(file.Name))
                {
                    continue;
                }

                var baseName = Path.GetFileNameWithoutExtension(file.Name);
                var sibling = node.Children.FirstOrDefault(c => WinPath.AreSame(c.Name, baseName));
                if (sibling is null)
                {
                    continue;
                }

                var key = (file.FullPath, file.Size, file.LastWriteUtc);
                if (_cache.GetOrAdd(key, _ => IsExtracted(file.FullPath, node.FullPath, baseName, cancellationToken)))
                {
                    found.Add(file);
                }
            }
        }

        return found;
    }

    /// <summary>True only if every file entry exists at the same relative path with the same size.</summary>
    public bool IsExtracted(string archivePath, string parentDirectory, string baseName, CancellationToken cancellationToken = default)
    {
        var entries = lister.List(archivePath, cancellationToken);
        if (entries is null || entries.Count > MaxEntries)
        {
            return false;
        }

        var files = entries.Where(e => !e.IsDirectory).ToList();
        if (files.Count == 0 || files.Any(e => !IsSafeRelative(e.RelativePath)))
        {
            return false; // empty, or a path that would point outside the folder (zip-slip): never conclude anything
        }

        // "X.zip" containing "X\..." extracted next to it lands in "<parent>\X\..." too: both layouts end in the same place.
        var prefix = baseName + "\\";
        var root = files.All(e => e.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            ? parentDirectory
            : WinPath.Combine(parentDirectory, baseName);
        foreach (var entry in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var onDisk = reader.GetEntry(WinPath.Combine(root, entry.RelativePath));
            if (onDisk is null || onDisk.IsDirectory || onDisk.IsCloudOnly || onDisk.Length != entry.Size)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The REVIEW suggestion for the archives found; null when there are none.</summary>
    public static Suggestion? ToSuggestion(IReadOnlyList<FileItem> archives)
    {
        ArgumentNullException.ThrowIfNull(archives);
        if (archives.Count == 0)
        {
            return null;
        }

        var paths = archives.Select(a => a.FullPath).ToList();
        var rule = new Rule
        {
            Id = RuleId,
            Name = "Arquivos já extraídos",
            Group = UsageGroup.Personal,
            Classification = Classification.Review,
            LiteralPaths = true,
            Explanation = "Arquivos (.zip, .7z, .rar) cujo conteúdo completo já existe, com os mesmos nomes e tamanhos, na pasta extraída ao lado.",
            Regeneration = "Não é regenerável a partir da app: vão para a Reciclagem. A pasta extraída fica intacta.",
            Paths = paths,
            Target = TargetKind.Entries,
            Method = CleanupMethod.Recycle,
        };
        var apparent = archives.Sum(a => a.Size);
        var reclaimable = archives.Where(a => a.LinkCount == 1).Sum(a => a.Size);
        return new Suggestion(rule, SuggestionKind.Cleanup, apparent, reclaimable, paths, [], archives.Max(a => a.LastWriteUtc));
    }

    private static bool IsSafeRelative(string path) =>
        path.Length > 0 && !Path.IsPathRooted(path) && !path.Contains(':', StringComparison.Ordinal)
        && !path.Split('\\').Any(part => part is ".." or "." || part.Length == 0);
}

/// <summary>Parses <c>7z l -slt -ba</c> output: blocks of "Key = Value" lines separated by blank lines.</summary>
public static class SevenZipListing
{
    public static IReadOnlyList<ArchiveEntry>? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var entries = new List<ArchiveEntry>();
        string? path = null;
        long? size = null;
        var isDirectory = false;

        void Flush()
        {
            if (path is not null)
            {
                entries.Add(new ArchiveEntry(path.Replace('/', '\\').TrimStart('\\'), size ?? 0, isDirectory));
            }

            path = null;
            size = null;
            isDirectory = false;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
            {
                Flush();
                continue;
            }

            var eq = line.IndexOf(" = ", StringComparison.Ordinal);
            if (eq < 0)
            {
                continue;
            }

            var key = line[..eq];
            var value = line[(eq + 3)..];
            switch (key)
            {
                case "Path":
                    Flush();
                    path = value;
                    break;
                case "Size":
                    size = long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : null;
                    break;
                case "Folder":
                    isDirectory |= value == "+";
                    break;
                case "Attributes":
                    isDirectory |= value.StartsWith('D');
                    break;
            }
        }

        Flush();
        return entries.Count == 0 || entries.Any(e => !e.IsDirectory && e.Size < 0) ? null : entries;
    }
}
