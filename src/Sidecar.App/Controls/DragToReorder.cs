using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Sidecar.App.Controls;

/// <summary>
/// Lets the rows of a list be dragged to another place in it. Set Command on the list; it gets a
/// <see cref="Reorder"/> when a row is dropped somewhere else. Moving the row is up to the command.
/// </summary>
public sealed class DragToReorder
{
    /// <summary>How far the mouse has to move before a press is a drag rather than a click.</summary>
    private const double Threshold = 6;

    /// <summary>How close to the edge of a scrolling area a drag starts scrolling it.</summary>
    private const double EdgeSize = 28;

    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<DragToReorder, ItemsControl, ICommand?>("Command");

    private static readonly AttachedProperty<DragToReorder?> GestureProperty =
        AvaloniaProperty.RegisterAttached<DragToReorder, ItemsControl, DragToReorder?>("Gesture");

    public static ICommand? GetCommand(ItemsControl list) => list.GetValue(CommandProperty);
    public static void SetCommand(ItemsControl list, ICommand? value) => list.SetValue(CommandProperty, value);

    static DragToReorder() => CommandProperty.Changed.AddClassHandler<ItemsControl>((list, _) =>
    {
        if (list.GetValue(GestureProperty) is null) list.SetValue(GestureProperty, new DragToReorder(list));
    });

    private readonly ItemsControl list;
    private readonly DispatcherTimer scroll = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private object? item;
    private Control? row;
    private Point start;
    private Point last;   // in the window, so scrolling under a still mouse keeps working
    private InsertLine? line;
    private IPointer? pointer;

    private DragToReorder(ItemsControl list)
    {
        this.list = list;
        // Buttons and list rows mark these as handled; a drag can start on them all the same.
        list.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        list.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        list.PointerCaptureLost += (_, e) => { if (ReferenceEquals(e.Source, list)) Stop(); };
        list.DetachedFromVisualTree += (_, _) => Stop();
        scroll.Tick += (_, _) => ScrollNearEdge();
    }

    private bool Dragging => line is not null;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        Stop();
        if (GetCommand(list) is null || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed || e.Source is not Visual source) return;
        for (var at = source; at is not null && at != list; at = at.GetVisualParent())
        {
            // Text to select, controls of their own, and lists inside this one keep their presses.
            if (at is TextBox or SelectableTextBlock or ComboBox or UserControl or ScrollBar) return;
            if (at is ItemsControl inner && GetCommand(inner) is not null) return;
            if (at is Control control && list.IndexFromContainer(control) is var index and >= 0) (row, item) = (control, list.Items[index]);
        }
        start = e.GetPosition(list);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (item is null || TopLevel.GetTopLevel(list) is not { } window) return;
        if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) { Stop(); return; }
        last = e.GetPosition(window);
        if (!Dragging)
        {
            if (Math.Abs(e.GetPosition(list).Y - start.Y) < Threshold || AdornerLayer.GetAdornerLayer(list) is not { } layer) return;
            // Taking the mouse from a pressed button also keeps it from counting as a click.
            pointer = e.Pointer;
            pointer.Capture(list);
            line = new InsertLine();
            AdornerLayer.SetAdornedElement(line, list);
            layer.Children.Add(line);
            row!.Opacity = 0.4;
            window.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            scroll.Start();
        }
        ShowPlace();
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!Dragging) { Stop(); return; }
        e.Handled = true;
        // The rows may have been read again during the drag; a row that's gone isn't moved.
        var (from, slot, dragged) = (list.Items.IndexOf(item), Place().Slot, item);
        Stop();
        var to = slot > from ? slot - 1 : slot;
        var move = new Reorder(dragged!, from, to);
        if (from >= 0 && to != from && GetCommand(list) is { } command && command.CanExecute(move)) command.Execute(move);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Stop();
        e.Handled = true;
    }

    private void Stop()
    {
        if (line is not null)
        {
            (line.Parent as AdornerLayer)?.Children.Remove(line);
            line = null;
            scroll.Stop();
            row!.Opacity = 1;
            TopLevel.GetTopLevel(list)?.RemoveHandler(InputElement.KeyDownEvent, OnKey);
            if (pointer?.Captured == list) pointer.Capture(null);
        }
        (item, row, pointer) = (null, null, null);
    }

    private void ShowPlace()
    {
        if (line is null) return;
        line.Y = Place().Y;
        line.InvalidateVisual();
    }

    /// <summary>The gap nearest the mouse: before which row, and where that is in the list.</summary>
    private (int Slot, double Y) Place()
    {
        var mouse = TopLevel.GetTopLevel(list)?.TranslatePoint(last, list)?.Y ?? 0;
        var place = (Slot: 0, Y: 0.0);
        for (var i = 0; i < list.ItemCount; i++)
        {
            // Rows scrolled far out of view aren't drawn.
            if (list.ContainerFromIndex(i) is not { } container || container.TranslatePoint(default, list)?.Y is not { } top) continue;
            if (mouse < top + container.Bounds.Height / 2) return (i, top);
            place = (i + 1, top + container.Bounds.Height);
        }
        return place;
    }

    private void ScrollNearEdge()
    {
        if (list.FindAncestorOfType<ScrollViewer>() is not { } area || TopLevel.GetTopLevel(list)?.TranslatePoint(last, area)?.Y is not { } y) return;
        var by = y < EdgeSize ? -10 : y > area.Bounds.Height - EdgeSize ? 10 : 0;
        if (by == 0) return;
        area.Offset = area.Offset.WithY(Math.Clamp(area.Offset.Y + by, 0, Math.Max(0, area.Extent.Height - area.Viewport.Height)));
        ShowPlace();
    }
}
