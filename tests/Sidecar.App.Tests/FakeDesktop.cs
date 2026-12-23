using Sidecar.App.Services;

namespace Sidecar.App.Tests;

/// <summary>Keeps what would have gone on the clipboard or been opened outside Sidecar.</summary>
internal sealed class FakeDesktop : IDesktop
{
    public List<string> Copied { get; } = [];
    public List<Uri> Opened { get; } = [];
    public void CopyText(string text) => Copied.Add(text);
    public void Open(Uri address) => Opened.Add(address);
}
