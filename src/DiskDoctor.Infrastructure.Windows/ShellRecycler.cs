using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.FileSystem;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.UI.Shell;

using DomainPath = DiskDoctor.Domain.Common.WinPath;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>
/// Recycle Bin via SHFileOperationW (ADR-0005), one item per call, on an STA thread.
/// FOF_WANTNUKEWARNING makes the shell warn instead of silently deleting items that cannot be recycled.
/// Permanent deletion is bottom-up and never follows reparse points.
/// </summary>
public sealed class ShellRecycler(IDirectoryReader reader) : IRecycler
{
    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;
    private const ushort FofWantNukeWarning = 0x4000;

    public OperationOutcome MoveToRecycleBin(string path)
    {
        var normalized = DomainPath.Normalize(path);
        if (normalized is null)
        {
            return new OperationOutcome(false, (int)WIN32_ERROR.ERROR_INVALID_NAME, "Caminho inválido.");
        }

        OperationOutcome outcome = new(false);
        var thread = new Thread(() => outcome = Recycle(normalized));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return outcome;
    }

    public OperationOutcome DeletePermanently(string path)
    {
        var normalized = DomainPath.Normalize(path);
        var entry = normalized is null ? null : reader.GetEntry(normalized);
        if (normalized is null || entry is null)
        {
            return new OperationOutcome(false, (int)WIN32_ERROR.ERROR_FILE_NOT_FOUND, "O item não existe.");
        }

        try
        {
            DeleteTree(normalized, entry);
            return OperationOutcome.Ok;
        }
        catch (IOException ex)
        {
            return new OperationOutcome(false, ex.HResult, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new OperationOutcome(false, ex.HResult, ex.Message);
        }
    }

    private static unsafe OperationOutcome Recycle(string path)
    {
        var from = path + "\0\0";
        fixed (char* pFrom = from)
        {
            var op = new SHFILEOPSTRUCTW
            {
                hwnd = HWND.Null,
                wFunc = FoDelete,
                pFrom = new PCZZWSTR(pFrom),
                pTo = default,
                fFlags = FofAllowUndo | FofWantNukeWarning | FofNoConfirmation | FofSilent | FofNoErrorUi,
            };
            var result = PInvoke.SHFileOperation(ref op);
            if (result != 0)
            {
                return new OperationOutcome(false, result, $"SHFileOperation falhou (0x{result:X}).");
            }

            return op.fAnyOperationsAborted
                ? new OperationOutcome(false, (int)WIN32_ERROR.ERROR_CANCELLED, "Operação cancelada (o item não cabia na Reciclagem ou foi cancelado).")
                : OperationOutcome.Ok;
        }
    }

    private void DeleteTree(string path, FsEntry entry)
    {
        var extended = ExtendedPath.Of(path);
        if (entry.IsDirectory && !entry.IsReparsePoint)
        {
            foreach (var child in reader.Enumerate(path))
            {
                DeleteTree(DomainPath.Combine(path, child.Name), child);
            }
        }

        if ((entry.Attributes & FileAttributeBits.ReadOnly) != 0)
        {
            _ = PInvoke.SetFileAttributes(extended, FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL);
        }

        // A directory reparse point (junction) is removed with RemoveDirectory, which deletes the link only.
        var ok = entry.IsDirectory ? PInvoke.RemoveDirectory(extended) : PInvoke.DeleteFile(extended);
        if (!ok)
        {
            throw new IOException($"Não foi possível apagar {path}.", System.Runtime.InteropServices.Marshal.GetLastPInvokeError());
        }
    }
}
