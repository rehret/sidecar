using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Sidecar.App.Controls;

/// <summary>Has a right-click on a row open the menu of its three-dot button, so the two never differ.</summary>
public static class RowMenu
{
    public static readonly AttachedProperty<bool> OpensProperty = AvaloniaProperty.RegisterAttached<Control, bool>("Opens", typeof(RowMenu));
    public static bool GetOpens(Control row) => row.GetValue(OpensProperty);
    public static void SetOpens(Control row, bool value) => row.SetValue(OpensProperty, value);

    static RowMenu() => OpensProperty.Changed.AddClassHandler<Control>((row, e) =>
    {
        row.ContextRequested -= Open;
        if (e.GetNewValue<bool>()) row.ContextRequested += Open;
    });

    private static void Open(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control row || row.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b is { IsVisible: true, Flyout: MenuFlyout }) is not { Flyout: MenuFlyout menu } button) return;
        menu.ShowAt(button, showAtPointer: e.TryGetPosition(row, out _));
        e.Handled = true;
    }
}
