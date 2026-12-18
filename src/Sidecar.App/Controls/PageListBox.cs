using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Sidecar.App.Controls;

/// <summary>
/// The sidebar's pages. Selecting one opens it, so a click selects when the button is let go rather than
/// when it goes down; a drag, which takes the mouse over in between, then opens nothing.
/// </summary>
public sealed class PageListBox : ListBox
{
    protected override Type StyleKeyOverride => typeof(ListBox);

    protected override bool ShouldTriggerSelection(Visual selectable, PointerEventArgs e) =>
        e.Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed => false,
            PointerUpdateKind.LeftButtonReleased => new Rect(selectable.Bounds.Size).Contains(e.GetPosition(selectable)),
            _ => base.ShouldTriggerSelection(selectable, e),
        };
}
