using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Sidecar.App.Controls;

/// <summary>A picture that fits the space it has. The wheel zooms at the pointer, dragging moves it, and a double click fits it again.</summary>
public sealed class PictureView : Control
{
    private const double Step = 1.2, Largest = 12;

    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<PictureView, Bitmap?>(nameof(Source));
    public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    private double? zoom;      // null while it fits
    private Point center;      // the point of the picture in the middle of the view, in its own pixels
    private (Point Pointer, Point Center)? drag;

    static PictureView()
    {
        AffectsRender<PictureView>(SourceProperty);
        ClipToBoundsProperty.OverrideDefaultValue<PictureView>(true);
    }

    private Size Pixels => Source is { } s ? new Size(s.PixelSize.Width, s.PixelSize.Height) : default;

    /// <summary>All of it in view. A small picture isn't blown up.</summary>
    private double Fit => Pixels is { Width: > 0, Height: > 0 } p ? Math.Min(1, Math.Min(Bounds.Width / p.Width, Bounds.Height / p.Height)) : 1;
    private double Scale => zoom ?? Fit;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty) Reset();
        else if (change.Property == BoundsProperty) InvalidateVisual();
    }

    private void Reset()
    {
        zoom = null;
        Cursor = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));   // so the wheel works beside the picture too
        if (Source is not { } picture) return;
        var size = Pixels * Scale;
        var middle = zoom is null ? new Point(Pixels.Width / 2, Pixels.Height / 2) : center;
        var corner = new Point(Bounds.Width / 2, Bounds.Height / 2) - middle * Scale;
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = Scale > 3 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality }))
            context.DrawImage(picture, new Rect(Pixels), new Rect(corner, size));
    }

    /// <summary>The picture never leaves the view: its edge stops at the view's, and a side that fits stays in the middle.</summary>
    private void MoveTo(Point wanted)
    {
        double Within(double at, double whole, double view)
        {
            var half = view / Scale / 2;
            return half * 2 >= whole ? whole / 2 : Math.Clamp(at, half, whole - half);
        }
        center = new Point(Within(wanted.X, Pixels.Width, Bounds.Width), Within(wanted.Y, Pixels.Height, Bounds.Height));
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Source is null) return;
        e.Handled = true;
        var from = e.GetPosition(this) - new Point(Bounds.Width / 2, Bounds.Height / 2);
        var middle = zoom is null ? new Point(Pixels.Width / 2, Pixels.Height / 2) : center;
        var under = middle + from / Scale;
        var wanted = Scale * Math.Pow(Step, e.Delta.Y);
        if (wanted <= Fit) { Reset(); return; }
        zoom = Math.Min(wanted, Math.Max(Largest, Fit));
        Cursor = new Cursor(StandardCursorType.SizeAll);
        MoveTo(under - from / Scale);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.ClickCount == 2) { Reset(); return; }
        if (zoom is not null && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) drag = (e.GetPosition(this), center);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (drag is { } from) MoveTo(from.Center - (e.GetPosition(this) - from.Pointer) / Scale);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        drag = null;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        drag = null;
    }
}
