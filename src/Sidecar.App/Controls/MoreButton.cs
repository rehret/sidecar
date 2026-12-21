using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Sidecar.App.Controls;

/// <summary>
/// Three dots that open what a right-click on the same row opens, so the two never differ. It shows with the
/// mouse over the nearest thing with the class "acts".
/// </summary>
public sealed class MoreButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);

    public MoreButton()
    {
        Classes.AddRange(["quiet", "small", "more"]);
        Focusable = true;
        ToolTip.SetTip(this, "More, also by right-clicking it");
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Content is not null) return;
        var dots = new Avalonia.Controls.Shapes.Path { Data = this.FindResource("IconMore") as Geometry };
        dots.Classes.AddRange(["icon", "dots"]);
        Content = dots;
    }

    /// <summary>Where it shows, what it shares its place with doesn't.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != OpacityProperty || Parent is not Panel place) return;
        foreach (var other in place.Children.Where(c => c.Classes.Contains("under"))) other.Classes.Set("covered", Opacity > 0);
    }

    protected override void OnClick()
    {
        foreach (var at in this.GetVisualAncestors().OfType<Control>())
            if (at.ContextFlyout is MenuFlyout menu) { Show(menu); return; }
        // Menus that depend on the row are built by whoever handles its right-click.
        RaiseEvent(new ContextRequestedEventArgs());
    }

    public void Show(MenuFlyout menu)
    {
        void Closed(object? sender, EventArgs e)
        {
            menu.Closed -= Closed;
            Classes.Remove("open");
        }
        Classes.Add("open");
        menu.Closed += Closed;
        menu.ShowAt(this);
    }
}
