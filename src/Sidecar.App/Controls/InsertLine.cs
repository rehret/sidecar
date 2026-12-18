using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Sidecar.App.Controls;

/// <summary>The line that shows where a dragged row will go.</summary>
internal sealed class InsertLine : Control
{
    public InsertLine() => IsHitTestVisible = false;

    public double Y { get; set; }

    public override void Render(DrawingContext context)
    {
        if (this.TryFindResource("AccentBrush", ActualThemeVariant, out var brush) && brush is IBrush accent)
            context.FillRectangle(accent, new Rect(0, Math.Clamp(Y - 1, 0, Math.Max(0, Bounds.Height - 2)), Bounds.Width, 2));
    }
}
