using System.Security.Cryptography;

using DiskDoctor.Domain.Duplicates;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>
/// SHA-256 of a file opened read-only with full sharing (never blocks other programs). The content is only hashed:
/// nothing is stored or logged (NFR-4). Partial = first and last 64 KiB plus the length.
/// </summary>
public sealed class FileHasher : IFileHasher
{
    private const int Chunk = 64 * 1024;

    public string? Hash(string path, HashScope scope, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024 * 1024, FileOptions.SequentialScan);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[scope == HashScope.Partial ? Chunk : 1024 * 1024];
            if (scope == HashScope.Partial)
            {
                sha.AppendData(BitConverter.GetBytes(stream.Length));
                sha.AppendData(buffer, 0, stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false));
                if (stream.Length > Chunk)
                {
                    stream.Seek(-Math.Min(Chunk, stream.Length - Chunk), SeekOrigin.End);
                    sha.AppendData(buffer, 0, stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false));
                }
            }
            else
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    sha.AppendData(buffer, 0, read);
                }
            }

            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // locked or gone: not compared
        }
    }
}
