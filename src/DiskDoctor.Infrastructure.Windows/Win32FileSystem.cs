using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.FileSystem;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

using DomainPath = DiskDoctor.Domain.Common.WinPath;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>Directory enumeration with FindFirstFileExW (ADR-0003): attributes, size, times and reparse tag in one call.</summary>
public sealed class Win32DirectoryReader : IDirectoryReader
{
    public IEnumerable<FsEntry> Enumerate(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(directoryPath);
        var entries = new List<FsEntry>();
        var pattern = ExtendedPath.Of(DomainPath.Combine(directoryPath, "*"));
        unsafe
        {
            WIN32_FIND_DATAW data;
            using var handle = PInvoke.FindFirstFileEx(
                pattern, FINDEX_INFO_LEVELS.FindExInfoBasic, &data, FINDEX_SEARCH_OPS.FindExSearchNameMatch, FIND_FIRST_EX_FLAGS.FIND_FIRST_EX_LARGE_FETCH);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error == (int)WIN32_ERROR.ERROR_FILE_NOT_FOUND)
                {
                    return entries; // empty volume root
                }

                throw Map(directoryPath, error);
            }

            do
            {
                var name = data.cFileName.ToString();
                if (name is "." or "..")
                {
                    continue;
                }

                entries.Add(ToEntry(name, data));
            }
            while (PInvoke.FindNextFile(handle, out data));

            var last = Marshal.GetLastPInvokeError();
            if (last != (int)WIN32_ERROR.ERROR_NO_MORE_FILES)
            {
                throw Map(directoryPath, last);
            }
        }

        return entries;
    }

    public FsEntry? GetEntry(string path)
    {
        var normalized = DomainPath.Normalize(path);
        if (normalized is null)
        {
            return null;
        }

        if (DomainPath.IsRoot(normalized))
        {
            return Directory.Exists(normalized)
                ? new FsEntry(normalized, FileAttributeBits.Directory, 0, Directory.GetLastWriteTimeUtc(normalized))
                : null;
        }

        unsafe
        {
            WIN32_FIND_DATAW data;
            using var handle = PInvoke.FindFirstFileEx(
                ExtendedPath.Of(normalized), FINDEX_INFO_LEVELS.FindExInfoBasic, &data, FINDEX_SEARCH_OPS.FindExSearchNameMatch, 0);
            return handle.IsInvalid ? null : ToEntry(data.cFileName.ToString(), data);
        }
    }

    private static FsEntry ToEntry(string name, in WIN32_FIND_DATAW data)
    {
        var attributes = data.dwFileAttributes;
        var size = ((long)data.nFileSizeHigh << 32) | data.nFileSizeLow;
        var tag = (attributes & FileAttributeBits.ReparsePoint) != 0 ? data.dwReserved0 : 0;
        return new FsEntry(name, attributes, size, FileTimes.ToUtc(data.ftLastWriteTime), tag);
    }

    private static DirectoryReadException Map(string path, int error) => error switch
    {
        (int)WIN32_ERROR.ERROR_ACCESS_DENIED => new DirectoryReadException(path, DirectoryReadError.AccessDenied, error),
        (int)WIN32_ERROR.ERROR_PATH_NOT_FOUND or (int)WIN32_ERROR.ERROR_FILE_NOT_FOUND or (int)WIN32_ERROR.ERROR_DIRECTORY
            => new DirectoryReadException(path, DirectoryReadError.NotFound, error),
        _ => new DirectoryReadException(path, DirectoryReadError.Other, error),
    };
}

/// <summary>
/// Link count and file id (ADR-0003): GetFileInformationByName on Windows 11 24H2+ (no handle opened),
/// otherwise CreateFile(FILE_READ_ATTRIBUTES) + GetFileInformationByHandle.
/// </summary>
public sealed class Win32FileIdentityProvider : IFileIdentityProvider
{
    private const uint FileReadAttributes = 0x80;
    private static int _byNameSupported = -1; // -1 unknown, 0 no, 1 yes

    public bool ForceHandleFallback { get; init; }

    public FileIdentity? TryGet(string filePath)
    {
        var path = ExtendedPath.Of(filePath);
        if (!ForceHandleFallback && Volatile.Read(ref _byNameSupported) != 0)
        {
            var result = TryByName(path);
            if (result is not null)
            {
                return result;
            }
        }

        return TryByHandle(path);
    }

    private static unsafe FileIdentity? TryByName(string path)
    {
        try
        {
            FILE_STAT_BASIC_INFORMATION info;
            var span = new Span<byte>(&info, sizeof(FILE_STAT_BASIC_INFORMATION));
            if (PInvoke.GetFileInformationByName(path, FILE_INFO_BY_NAME_CLASS.FileStatBasicByNameInfo, span))
            {
                Volatile.Write(ref _byNameSupported, 1);
                var id = info.FileId128.Identifier.AsReadOnlySpan();
                var fileId = BitConverter.ToUInt64(id[..8]) | ((UInt128)BitConverter.ToUInt64(id[8..16]) << 64);
                return new FileIdentity(info.NumberOfLinks, (ulong)info.VolumeSerialNumber, fileId);
            }

            if (Marshal.GetLastPInvokeError() is (int)WIN32_ERROR.ERROR_NOT_SUPPORTED or (int)WIN32_ERROR.ERROR_INVALID_PARAMETER or (int)WIN32_ERROR.ERROR_CALL_NOT_IMPLEMENTED)
            {
                Volatile.Write(ref _byNameSupported, 0);
            }

            return null;
        }
        catch (EntryPointNotFoundException)
        {
            Volatile.Write(ref _byNameSupported, 0); // older than Windows 11 24H2
            return null;
        }
    }

    private static FileIdentity? TryByHandle(string path)
    {
        using var handle = PInvoke.CreateFile(
            path,
            FileReadAttributes,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
            null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT,
            null);
        if (handle.IsInvalid || !PInvoke.GetFileInformationByHandle(handle, out var info))
        {
            return null;
        }

        var fileId = ((UInt128)info.nFileIndexHigh << 32) | info.nFileIndexLow;
        return new FileIdentity(info.nNumberOfLinks, info.dwVolumeSerialNumber, fileId);
    }
}

/// <summary>Resolves the final path (follows junctions/symlinks, expands 8.3 names) for deny-list checks (ADR-0005).</summary>
public sealed class Win32PathCanonicalizer : IPathCanonicalizer
{
    public string? Canonicalize(string path)
    {
        var normalized = DomainPath.Normalize(path);
        if (normalized is null)
        {
            return null;
        }

        using var handle = PInvoke.CreateFile(
            ExtendedPath.Of(normalized),
            0,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
            null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS,
            null);
        if (handle.IsInvalid)
        {
            return null;
        }

        Span<char> buffer = stackalloc char[1024];
        var length = PInvoke.GetFinalPathNameByHandle(handle, buffer, GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED);
        if (length == 0)
        {
            return null;
        }

        if (length > buffer.Length)
        {
            var large = new char[length];
            length = PInvoke.GetFinalPathNameByHandle(handle, large, GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED);
            return length == 0 || length > large.Length ? null : DomainPath.Normalize(new string(large, 0, (int)length));
        }

        return DomainPath.Normalize(new string(buffer[..(int)length]));
    }
}

internal static class ExtendedPath
{
    /// <summary>Adds the \\?\ prefix so paths longer than MAX_PATH work (NFR-9).</summary>
    public static string Of(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return path;
        }

        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }
}

internal static class FileTimes
{
    public static DateTime ToUtc(FILETIME time)
    {
        var ticks = ((long)(uint)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;
        return ticks <= 0 ? DateTime.MinValue : DateTime.FromFileTimeUtc(ticks);
    }
}
