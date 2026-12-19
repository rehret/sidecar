using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Sidecar.App.Controls;

/// <summary>Empties the text box it's in. Only there while something is typed.</summary>
public sealed class ClearButton : Button
{
    private TextBox? box;

    public ClearButton()
    {
        IsVisible = false;
        Focusable = false;
        AutomationProperties.SetName(this, "Clear");
        ToolTip.SetTip(this, "Clear");
    }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        box = this.FindAncestorOfType<TextBox>();
        if (box is not null) box.PropertyChanged += OnBoxChanged;
        Follow();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (box is not null) box.PropertyChanged -= OnBoxChanged;
        box = null;
    }

    private void OnBoxChanged(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == TextBox.TextProperty) Follow(); }

    private void Follow() => IsVisible = !string.IsNullOrEmpty(box?.Text);

    protected override void OnClick()
    {
        base.OnClick();
        box?.SetCurrentValue(TextBox.TextProperty, "");
        box?.Focus();
    }
}
