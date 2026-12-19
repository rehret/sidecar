using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Sidecar.App.Controls;

/// <summary>A ring filled clockwise from the top, by a share from 0 to 1.</summary>
public sealed class ProgressRing : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ProgressRing, double>(nameof(Value));
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Track));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<double> ThicknessProperty = AvaloniaProperty.Register<ProgressRing, double>(nameof(Thickness), 3);

    static ProgressRing() => AffectsRender<ProgressRing>(ThicknessProperty, ValueProperty, TrackProperty, FillProperty);

    public double Thickness { get => GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public override void Render(DrawingContext context)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = Math.Min(Bounds.Width, Bounds.Height) / 2 - Thickness / 2;
        context.DrawEllipse(null, new Pen(Track, Thickness), center, radius, radius);
        if (Value <= 0) return;
        var pen = new Pen(Fill, Thickness, lineCap: PenLineCap.Round);
        if (Value >= 1) { context.DrawEllipse(null, pen, center, radius, radius); return; }
        var angle = Value * 2 * Math.PI;
        var arc = new StreamGeometry();
        using (var draw = arc.Open())
        {
            draw.BeginFigure(new Point(center.X, center.Y - radius), false);
            draw.ArcTo(new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle)), new Size(radius, radius), 0, Value > 0.5, SweepDirection.Clockwise);
            draw.EndFigure(false);
        }
        context.DrawGeometry(null, pen, arc);
    }
}
