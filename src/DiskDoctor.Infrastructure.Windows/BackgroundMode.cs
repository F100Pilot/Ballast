using Windows.Win32;
using Windows.Win32.System.Threading;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>
/// Windows "background processing mode" for the current process: lowers CPU, I/O and memory priority so a
/// scheduled scan stays unnoticeable while the user works (PROCESS_MODE_BACKGROUND_BEGIN).
/// </summary>
public static class BackgroundMode
{
    public static bool TryEnter() => PInvoke.SetPriorityClass(PInvoke.GetCurrentProcess(), PROCESS_CREATION_FLAGS.PROCESS_MODE_BACKGROUND_BEGIN);
}
