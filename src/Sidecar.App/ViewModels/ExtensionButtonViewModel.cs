using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;

namespace Sidecar.App.ViewModels;

/// <summary>An extension's button in the page bar, which opens its popup in the extension panel.</summary>
public sealed partial class ExtensionButtonViewModel(ExtensionPage popup, Action<ExtensionPage> open)
{
    private Bitmap? icon;
    private bool iconRead;

    public ExtensionPage Popup => popup;
    public string Name => popup.Name;

    /// <summary>Its icon; null when there's none or it can't be read, and the first letter of its name shows instead.</summary>
    public Bitmap? Icon
    {
        get
        {
            if (iconRead) return icon;
            iconRead = true;
            try { icon = popup.IconPath is { } path ? new Bitmap(path) : null; }
            catch (Exception) { icon = null; }   // not a picture Avalonia reads, such as an SVG
            return icon;
        }
    }

    public bool HasNoIcon => Icon is null;
    public string Letter => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";

    [RelayCommand]
    private void Open() => open(popup);
}
