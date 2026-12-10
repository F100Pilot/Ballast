using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace DiskDoctor.Infrastructure.Windows;

/// <summary>
/// Native title bar in dark mode with the app's own caption and text colours (Windows 11 DWM attributes).
/// Keeps the native caption buttons, snap layouts and accessibility. Unsupported attributes are ignored.
/// </summary>
public static class DarkTitleBar
{
    /// <param name="captionRgb">Caption colour as 0x00RRGGBB.</param>
    /// <param name="textRgb">Title text colour as 0x00RRGGBB.</param>
    public static unsafe void Apply(nint windowHandle, uint captionRgb, uint textRgb)
    {
        var hwnd = new HWND((void*)windowHandle);
        int dark = 1;
        _ = PInvoke.DwmSetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int));

        // COLORREF is 0x00BBGGRR.
        uint caption = ToColorRef(captionRgb);
        uint text = ToColorRef(textRgb);
        uint border = caption;
        _ = PInvoke.DwmSetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_CAPTION_COLOR, &caption, sizeof(uint));
        _ = PInvoke.DwmSetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_TEXT_COLOR, &text, sizeof(uint));
        _ = PInvoke.DwmSetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR, &border, sizeof(uint));
    }

    internal static uint ToColorRef(uint rgb) => ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);
}
