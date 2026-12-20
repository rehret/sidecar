using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Sidecar.App.Controls;

/// <summary>
/// The sidebar's pages. Selecting one opens it, so a click selects when the button is let go rather than
/// when it goes down; a drag, which takes the mouse over in between, then opens nothing.
/// </summary>
public sealed class PageListBox : ListBox
{
    protected override Type StyleKeyOverride => typeof(ListBox);

    /// <summary>A button in a row does its own thing.</summary>
    public static bool IsOnButton(RoutedEventArgs e) => (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;

    protected override bool ShouldTriggerSelection(Visual selectable, PointerEventArgs e) =>
        e.Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed => false,
            // With Ctrl held, a click would take the selection off, and there's always a page behind the list.
            PointerUpdateKind.LeftButtonReleased => !IsOnButton(e) && e.KeyModifiers == KeyModifiers.None && new Rect(selectable.Bounds.Size).Contains(e.GetPosition(selectable)),
            _ => base.ShouldTriggerSelection(selectable, e),
        };
}
