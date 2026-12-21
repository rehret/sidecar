using Avalonia;
using Avalonia.Controls;
using Sidecar.App.Controls;

namespace Sidecar.App.Tests;

public sealed class BalancedColumnsTests
{
    private static Border Box(double height, Dock? side = null)
    {
        var box = new Border { Height = height };
        BalancedColumns.SetSide(box, side);
        return box;
    }

    private static BalancedColumns Laid(params Control[] children)
    {
        var panel = new BalancedColumns { Spacing = 10 };
        panel.Children.AddRange(children);
        Lay(panel);
        return panel;
    }

    private static void Lay(BalancedColumns panel)
    {
        panel.InvalidateMeasure();   // outside a window nothing passes on that a child changed
        panel.Measure(new Size(1000, double.PositiveInfinity));
        panel.Arrange(new Rect(panel.DesiredSize));
    }

    private static bool IsRight(Control box) => box.Bounds.X > 0;

    [Fact]
    public void What_has_no_side_fills_up_the_shorter_column()
    {
        Border left = Box(100, Dock.Left), right = Box(500, Dock.Right), first = Box(450), second = Box(50);
        var panel = Laid(left, right, first, second);
        Assert.Equal((false, 110d), (IsRight(first), first.Bounds.Y));
        Assert.Equal((true, 510d), (IsRight(second), second.Bounds.Y));
        Assert.Equal(560, panel.DesiredSize.Height);
    }

    [Fact]
    public void It_stays_where_it_is_for_a_small_difference()
    {
        Border left = Box(300, Dock.Left), right = Box(250, Dock.Right), other = Box(50);
        var panel = Laid(left, right, other);
        Assert.True(IsRight(other));
        right.Height = 350;   // someone types a few lines
        Lay(panel);
        Assert.True(IsRight(other));
        right.Height = 600;
        Lay(panel);
        Assert.False(IsRight(other));
    }

    [Fact]
    public void Without_room_what_has_no_side_follows_the_right_column()
    {
        Border left = Box(100, Dock.Left), right = Box(200, Dock.Right), other = Box(50);
        var panel = Laid(left, right, other);
        (panel.IsWide, panel.RightFirst) = (false, true);
        Lay(panel);
        Assert.Equal([0d, 210d, 270d], new[] { right, other, left }.Select(b => b.Bounds.Y));
        Assert.All(new[] { right, left, other }, b => Assert.Equal((0d, 1000d), (b.Bounds.X, b.Bounds.Width)));
        panel.RightFirst = false;
        Lay(panel);
        Assert.Equal([0d, 110d, 320d], new[] { left, right, other }.Select(b => b.Bounds.Y));
    }
}
