using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>
/// One Windows notification from a notification-area icon (Shell_NotifyIcon with NIF_INFO; shown as a toast on
/// Windows 10/11). No admin, no network, no app registration. Dispose removes the icon.
/// </summary>
public sealed class TrayNotifier : IDisposable
{
    private const uint IconId = 1;
    private readonly HWND _window;
    private readonly HICON _icon;
    private bool _shown;
    private bool _disposed;

    private TrayNotifier(HWND window, HICON icon)
    {
        _window = window;
        _icon = icon;
    }

    /// <summary>Shows a warning notification. Returns null if the shell refused (e.g. no desktop session).</summary>
    public static TrayNotifier? Show(nint windowHandle, string title, string text, string? iconSourcePath)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);
        var icon = LoadIcon(iconSourcePath);
        var notifier = new TrayNotifier((HWND)windowHandle, icon);
        var data = notifier.Data();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_INFO;
        data.szTip = Truncate("DiskDoctor", 127);
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(text, 255);
        data.dwInfoFlags = NOTIFY_ICON_INFOTIP_FLAGS.NIIF_WARNING;
        notifier._shown = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, in data);
        if (notifier._shown)
        {
            return notifier;
        }

        notifier.Dispose();
        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_shown)
        {
            var data = Data();
            PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, in data);
            _shown = false;
        }

        if (!_icon.IsNull)
        {
            PInvoke.DestroyIcon(_icon);
        }
    }

    private static HICON LoadIcon(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return default;
        }

        Span<HICON> small = stackalloc HICON[1];
        return PInvoke.ExtractIconEx(path, 0, default, small) > 0 ? small[0] : default;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";

    private unsafe NOTIFYICONDATAW Data() => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = _window,
        uID = IconId,
        hIcon = _icon,
    };
}
