using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;

namespace Sidecar.App.Services.Dialogs;

/// <summary>Colors a window's title bar to match its content. Windows 11 only; elsewhere the title bar stays as it is.</summary>
public static class WindowFrame
{
    private const int DWMWA_CAPTION_COLOR = 35;

    public static void MatchTitleBar(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        window.Opened += (_, _) => ColorTitleBar(window);
        window.ActualThemeVariantChanged += (_, _) => ColorTitleBar(window);
    }

    private static void ColorTitleBar(Window window)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } handle) return;
        if (!window.TryFindResource("FrameBrush", window.ActualThemeVariant, out var found) || found is not ISolidColorBrush { Color: var color }) return;
        // Windows reads the color as blue, green, red from the high byte down.
        var blueGreenRed = color.R | color.G << 8 | color.B << 16;
        _ = DwmSetWindowAttribute(handle, DWMWA_CAPTION_COLOR, ref blueGreenRed, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
