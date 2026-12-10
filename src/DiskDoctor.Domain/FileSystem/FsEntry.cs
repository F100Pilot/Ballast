namespace DiskDoctor.Domain.FileSystem;

/// <summary>Subset of Win32 FILE_ATTRIBUTE_* values used by the domain.</summary>
public static class FileAttributeBits
{
    public const uint ReadOnly = 0x1;
    public const uint Hidden = 0x2;
    public const uint System = 0x4;
    public const uint Directory = 0x10;
    public const uint ReparsePoint = 0x400;
    public const uint Offline = 0x1000;
    public const uint RecallOnOpen = 0x40000;
    public const uint RecallOnDataAccess = 0x400000;
}

/// <summary>Reparse tag helpers (winnt.h).</summary>
public static class ReparseTags
{
    public const uint NameSurrogateBit = 0x20000000;
    public const uint MountPoint = 0xA0000003;
    public const uint Symlink = 0xA000000C;
    public const uint CloudFiles = 0x9000001A;

    /// <summary>IsReparseTagNameSurrogate: the reparse point refers to another named entity (junction, symlink, mount point).</summary>
    public static bool IsNameSurrogate(uint tag) => (tag & NameSurrogateBit) != 0;
}

/// <summary>A directory entry as returned by enumeration (no extra file opens).</summary>
public sealed record FsEntry(string Name, uint Attributes, long Length, DateTime LastWriteUtc, uint ReparseTag = 0)
{
    public bool IsDirectory => (Attributes & FileAttributeBits.Directory) != 0;

    public bool IsReparsePoint => (Attributes & FileAttributeBits.ReparsePoint) != 0;

    /// <summary>Junctions, symlinks and mount points: never followed nor counted (ADR-0003).</summary>
    public bool IsLink => IsReparsePoint && ReparseTags.IsNameSurrogate(ReparseTag);

    /// <summary>Cloud placeholder whose data is not local (OneDrive Files On-Demand).</summary>
    public bool IsCloudOnly => (Attributes & (FileAttributeBits.Offline | FileAttributeBits.RecallOnDataAccess)) != 0;
}

/// <summary>Physical identity of a file. <see cref="LinkCount"/> &gt; 1 means hardlinked.</summary>
public readonly record struct FileIdentity(uint LinkCount, ulong VolumeSerial, UInt128 FileId);

public enum DirectoryReadError
{
    AccessDenied,
    NotFound,
    Other,
}

public sealed class DirectoryReadException : IOException
{
    public DirectoryReadException(string path, DirectoryReadError error, int nativeErrorCode)
        : base($"Cannot read '{path}' ({error}, code {nativeErrorCode}).")
    {
        DirectoryPath = path;
        Error = error;
        NativeErrorCode = nativeErrorCode;
    }

    public DirectoryReadException()
    {
        DirectoryPath = string.Empty;
    }

    public DirectoryReadException(string message)
        : base(message)
    {
        DirectoryPath = string.Empty;
    }

    public DirectoryReadException(string message, Exception innerException)
        : base(message, innerException)
    {
        DirectoryPath = string.Empty;
    }

    public string DirectoryPath { get; }

    public DirectoryReadError Error { get; }

    public int NativeErrorCode { get; }
}

/// <summary>Port: enumerates direct children of a directory. Throws <see cref="DirectoryReadException"/>.</summary>
public interface IDirectoryReader
{
    IEnumerable<FsEntry> Enumerate(string directoryPath);

    /// <summary>Metadata of a single path, or null if it does not exist.</summary>
    FsEntry? GetEntry(string path);
}

/// <summary>Port: physical identity (link count, file id) of a file without reading its data.</summary>
public interface IFileIdentityProvider
{
    FileIdentity? TryGet(string filePath);
}
