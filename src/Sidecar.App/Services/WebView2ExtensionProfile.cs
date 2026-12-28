using Microsoft.Web.WebView2.Core;

namespace Sidecar.App.Services;

/// <summary>The extensions of WebView2's profile.</summary>
public sealed class WebView2ExtensionProfile(CoreWebView2Profile profile) : IExtensionProfile
{
    public async Task<string> AddAsync(string folder) => (await profile.AddBrowserExtensionAsync(folder)).Id;

    public async Task SetOnAsync(string id, bool on)
    {
        if (await FindAsync(id) is { } extension && extension.IsEnabled != on) await extension.EnableAsync(on);
    }

    public async Task RemoveAsync(string id)
    {
        if (await FindAsync(id) is { } extension) await extension.RemoveAsync();
    }

    private async Task<CoreWebView2BrowserExtension?> FindAsync(string id) =>
        (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(e => e.Id == id);
}
