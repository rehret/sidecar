namespace Sidecar.App.Services;

/// <summary>A page of an extension's own, such as the popup its button opens, shown in the extension panel.</summary>
/// <param name="Name">The extension's name.</param>
/// <param name="IconPath">Its icon file, for its button; null when it has none.</param>
public sealed record ExtensionPage(string Name, Uri Address, string? IconPath = null)
{
    /// <summary>The extension's id, which is the host of its pages' addresses.</summary>
    public string ExtensionId => Address.Host;
}
