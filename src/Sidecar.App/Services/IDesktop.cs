namespace Sidecar.App.Services;

/// <summary>What's outside Sidecar: the clipboard, and the programs Windows has for web pages and files.</summary>
public interface IDesktop
{
    void CopyText(string text);

    /// <summary>Opens a web address, or a file, in the program that Windows has for it.</summary>
    void Open(Uri address);
}
