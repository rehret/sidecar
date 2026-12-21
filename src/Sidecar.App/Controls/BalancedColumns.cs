using Avalonia;
using Avalonia.Controls;

namespace Sidecar.App.Controls;

/// <summary>
/// Two columns, the left one wider. Children with a side stay there; the others fill up whichever column is shorter,
/// so one doesn't run on beside empty space. Without room it's one column.
/// </summary>
public sealed class BalancedColumns : Panel
{
    private const double LeftShare = 1.75 / 2.75;
    /// <summary>A child stays where it was until the other column is this much shorter, so it doesn't jump while someone types.</summary>
    private const double Reluctance = 120;

    public static readonly AttachedProperty<Dock?> SideProperty = AvaloniaProperty.RegisterAttached<BalancedColumns, Control, Dock?>("Side");
    public static Dock? GetSide(Control child) => child.GetValue(SideProperty);
    public static void SetSide(Control child, Dock? side) => child.SetValue(SideProperty, side);

    public static readonly StyledProperty<bool> IsWideProperty = AvaloniaProperty.Register<BalancedColumns, bool>(nameof(IsWide), true);
    public bool IsWide { get => GetValue(IsWideProperty); set => SetValue(IsWideProperty, value); }

    public static readonly StyledProperty<bool> RightFirstProperty = AvaloniaProperty.Register<BalancedColumns, bool>(nameof(RightFirst));
    /// <summary>In one column, what's for the right one comes first.</summary>
    public bool RightFirst { get => GetValue(RightFirstProperty); set => SetValue(RightFirstProperty, value); }

    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<BalancedColumns, double>(nameof(Spacing));
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    private readonly Dictionary<Control, bool> wasRight = [];
    private readonly List<(Control Child, bool Right, double Top)> places = [];

    static BalancedColumns() => AffectsMeasure<BalancedColumns>(IsWideProperty, RightFirstProperty, SpacingProperty);

    public static double LeftWidth(double all, double spacing) => Math.Max(0, (all - spacing) * LeftShare);
    private double RightWidth(double all) => Math.Max(0, all - Spacing - LeftWidth(all, Spacing));

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 1000 : availableSize.Width;
        double left = 0, right = 0;
        places.Clear();
        void Place(Control child, bool onRight)
        {
            child.Measure(new Size(!IsWide ? width : onRight ? RightWidth(width) : LeftWidth(width, Spacing), double.PositiveInfinity));
            ref var height = ref onRight && IsWide ? ref right : ref left;
            var size = child.DesiredSize.Height;
            var top = height > 0 && size > 0 ? height + Spacing : height;
            places.Add((child, onRight && IsWide, top));
            height = top + size;
        }

        // In one column, what has no side follows what's for the right one.
        Control[] lefts = [.. Children.Where(c => GetSide(c) == Dock.Left)], rights = [.. Children.Where(c => GetSide(c) == Dock.Right)];
        foreach (var child in IsWide || !RightFirst ? lefts : []) Place(child, false);
        foreach (var child in rights) Place(child, true);
        foreach (var child in Children.Where(c => GetSide(c) is null))
        {
            var onRight = IsWide && (wasRight.TryGetValue(child, out var was) ? was ? right <= left + Reluctance : right + Reluctance < left : right < left);
            Place(child, onRight);
            // Hidden, or in one column, it has no place to keep to.
            if (IsWide && child.IsVisible) wasRight[child] = onRight; else wasRight.Remove(child);
        }
        if (!IsWide && RightFirst) foreach (var child in lefts) Place(child, false);
        return new Size(width, Math.Max(left, right));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var leftWidth = IsWide ? LeftWidth(finalSize.Width, Spacing) : finalSize.Width;
        foreach (var (child, right, top) in places)
            child.Arrange(right ? new Rect(leftWidth + Spacing, top, RightWidth(finalSize.Width), child.DesiredSize.Height) : new Rect(0, top, leftWidth, child.DesiredSize.Height));
        return finalSize;
    }
}
