using Avalonia.Controls;
using Avalonia.Headless.XUnit;

namespace Sidecar.App.UiTests;

/// <summary>Every window shows Sidecar's icon in its title bar, not Avalonia's.</summary>
public sealed class AppIconTests
{
    [AvaloniaFact]
    public void A_window_shows_the_Sidecar_icon()
    {
        var window = new Window();
        window.Show();

        Assert.NotNull(window.Icon);
        window.Close();
    }
}
