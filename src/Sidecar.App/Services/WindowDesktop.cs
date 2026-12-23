using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace Sidecar.App.Services;

/// <summary>The clipboard and the programs outside Sidecar, as one window reaches them.</summary>
public sealed class WindowDesktop(Window window) : IDesktop
{
    public void CopyText(string text) => _ = window.Clipboard?.SetTextAsync(text);

    public void Open(Uri address) => _ = address.IsFile ? window.Launcher.LaunchFileInfoAsync(new FileInfo(address.LocalPath)) : window.Launcher.LaunchUriAsync(address);
}
