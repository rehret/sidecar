using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Sidecar.App.ViewModels.Reference;

namespace Sidecar.App.Views.Reference;

/// <summary>
/// The reference items that are open, as panes: nested columns and rows with a divider to drag between each two.
/// A pane is moved by dragging its bar onto an edge of another, which shows where it will land.
/// </summary>
public sealed class PaneLayoutView : Panel
{
    // The theme makes a GridSplitter at least 6 wide; a narrower column lets it cover the pane beside it.
    private const double LeastWidth = 300, LeastHeight = 140, DragStart = 6, DividerSize = 6;

    private readonly Border tree = new();
    private readonly Border dropMark = new() { Classes = { "dropMark" }, IsVisible = false, IsHitTestVisible = false, Opacity = 0.35 };
    private readonly Canvas overlay = new() { IsHitTestVisible = false };
    private readonly Dictionary<ReferenceItemViewModel, Border> paneViews = [];   // kept while open, so a picture keeps its zoom
    private ReferenceViewModel? reference;
    private Drag? drag;

    /// <summary>A bar pressed and perhaps being dragged; where it would land, once over another pane's edge.</summary>
    private sealed record Drag(ReferenceItemViewModel Item, Point From, IPointer Pointer)
    {
        public bool IsMoving { get; set; }
        public (ReferenceItemViewModel Target, PaneEdge Edge)? Landing { get; set; }
    }

    public PaneLayoutView()
    {
        overlay.Children.Add(dropMark);
        Children.Add(tree);
        Children.Add(overlay);
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        PointerCaptureLost += (_, _) => EndDrag();
        DataContextChanged += (_, _) => Watch(DataContext as ReferenceViewModel);
    }

    private void Watch(ReferenceViewModel? watched)
    {
        if (reference is not null) reference.Panes.Changed -= LayOut;
        reference = watched;
        if (watched is not null) watched.Panes.Changed += LayOut;
        LayOut();
    }

    // ---- laying out ----

    private void LayOut()
    {
        var open = reference?.Panes.Panes.Select(p => p.Item).ToHashSet() ?? [];
        tree.Child = null;   // one pane alone sits right in it
        foreach (var (item, view) in paneViews.ToList())
        {
            (view.Parent as Panel)?.Children.Remove(view);
            if (!open.Contains(item)) paneViews.Remove(item);
        }
        tree.Child = reference?.Panes.Root is { } root ? ViewOf(root) : null;
    }

    private Control ViewOf(PaneNode<ReferenceItemViewModel> node) => node switch
    {
        ItemPane<ReferenceItemViewModel> pane => PaneViewOf(pane.Item),
        PaneSplit<ReferenceItemViewModel> split => SplitView(split),
        _ => new Panel(),
    };

    private Border PaneViewOf(ReferenceItemViewModel item)
    {
        if (paneViews.TryGetValue(item, out var known)) return known;
        // The item's view itself, not a template for it: a template is applied again each time the pane is put back,
        // as when it's moved, and a new view would lose a picture's zoom and a website's page.
        var view = new Border { Child = new ReferenceItemView { DataContext = item } };
        paneViews[item] = view;
        return view;
    }

    /// <summary>A grid with a place for each child, sized by its share, and a divider between each two that keeps the shares it's dragged to.</summary>
    private Grid SplitView(PaneSplit<ReferenceItemViewModel> split)
    {
        var grid = new Grid();
        var columns = split.Direction == SplitDirection.Columns;
        var places = new List<DefinitionBase>();
        for (var i = 0; i < split.Children.Count; i++)
        {
            if (i > 0) AddDivider(grid, columns, () => KeepShares(split, places));
            var share = new GridLength(split.Weights[i], GridUnitType.Star);
            DefinitionBase place = columns ? new ColumnDefinition(share) { MinWidth = LeastWidth } : new RowDefinition(share) { MinHeight = LeastHeight };
            AddPlace(grid, columns, place, ViewOf(split.Children[i]));
            places.Add(place);
        }
        return grid;
    }

    private void AddDivider(Grid grid, bool columns, Action dragged)
    {
        var divider = new GridSplitter
        {
            ResizeDirection = columns ? GridResizeDirection.Columns : GridResizeDirection.Rows,
            Classes = { "paneDivider" },
        };
        divider.DragCompleted += (_, _) => dragged();
        AddPlace(grid, columns, columns ? new ColumnDefinition(DividerSize, GridUnitType.Pixel) : new RowDefinition(DividerSize, GridUnitType.Pixel), divider);
    }

    private static void AddPlace(Grid grid, bool columns, DefinitionBase place, Control control)
    {
        if (columns)
        {
            grid.ColumnDefinitions.Add((ColumnDefinition)place);
            Grid.SetColumn(control, grid.ColumnDefinitions.Count - 1);
        }
        else
        {
            grid.RowDefinitions.Add((RowDefinition)place);
            Grid.SetRow(control, grid.RowDefinitions.Count - 1);
        }
        grid.Children.Add(control);
    }

    private void KeepShares(PaneSplit<ReferenceItemViewModel> split, List<DefinitionBase> places) =>
        reference?.Panes.SetWeights(split, places.Select(p => p is ColumnDefinition c ? c.ActualWidth : ((RowDefinition)p).ActualHeight).ToList());

    // ---- clicking and dragging ----

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (PaneAt(e.Source as Visual) is not { } item) return;
        if (!IsOnBar(e.Source as Visual)) return;
        if (reference?.HasSeveral != true || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        drag = new Drag(item, e.GetPosition(this), e.Pointer);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (drag is null || e.Pointer != drag.Pointer) return;
        var at = e.GetPosition(this);
        if (!drag.IsMoving)
        {
            if (Math.Abs(at.X - drag.From.X) < DragStart && Math.Abs(at.Y - drag.From.Y) < DragStart) return;
            drag.IsMoving = true;
            CoverSites(true);
            e.Pointer.Capture(this);
            Cursor = new Cursor(StandardCursorType.DragMove);
        }
        drag.Landing = LandingAt(at, drag.Item);
        ShowLanding(drag.Landing);
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (drag is null) return;
        var done = drag;
        EndDrag();
        if (!done.IsMoving) return;
        e.Pointer.Capture(null);
        if (done.Landing is { } landing) reference?.MovePane(done.Item, landing.Target, landing.Edge);
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (drag?.IsMoving == true) CoverSites(false);
        drag = null;
        dropMark.IsVisible = false;
        Cursor = null;
    }

    /// <summary>Websites are drawn over the window by Windows, so they're hidden while a pane is dragged, or the shading wouldn't show over them.</summary>
    private void CoverSites(bool covered)
    {
        foreach (var site in this.GetVisualDescendants().OfType<Controls.SiteView>()) site.IsCovered = covered;
    }

    /// <summary>The pane under a point, other than the one being dragged, and the edge of it the point is near.</summary>
    private (ReferenceItemViewModel Target, PaneEdge Edge)? LandingAt(Point at, ReferenceItemViewModel dragged)
    {
        foreach (var (item, view) in paneViews)
        {
            if (item == dragged || BoundsIn(view) is not { } bounds || !bounds.Contains(at)) continue;
            return PaneLayout<ReferenceItemViewModel>.EdgeAt(bounds.Width, bounds.Height, at.X - bounds.X, at.Y - bounds.Y) is { } edge ? (item, edge) : null;
        }
        return null;
    }

    /// <summary>Shades the half of the pane the dragged one would take.</summary>
    private void ShowLanding((ReferenceItemViewModel Target, PaneEdge Edge)? landing)
    {
        if (landing is not { } place || BoundsIn(paneViews[place.Target]) is not { } bounds)
        {
            dropMark.IsVisible = false;
            return;
        }
        var half = place.Edge switch
        {
            PaneEdge.Left => new Rect(bounds.X, bounds.Y, bounds.Width / 2, bounds.Height),
            PaneEdge.Right => new Rect(bounds.X + bounds.Width / 2, bounds.Y, bounds.Width / 2, bounds.Height),
            PaneEdge.Top => new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height / 2),
            _ => new Rect(bounds.X, bounds.Y + bounds.Height / 2, bounds.Width, bounds.Height / 2),
        };
        Canvas.SetLeft(dropMark, half.X);
        Canvas.SetTop(dropMark, half.Y);
        dropMark.Width = half.Width;
        dropMark.Height = half.Height;
        dropMark.IsVisible = true;
    }

    private Rect? BoundsIn(Visual view) => view.TranslatePoint(new Point(0, 0), this) is { } corner ? new Rect(corner, view.Bounds.Size) : null;

    private ReferenceItemViewModel? PaneAt(Visual? source)
    {
        for (var at = source; at is not null && at != this; at = at.GetVisualParent())
            if (at is Border border && paneViews.FirstOrDefault(p => p.Value == border).Key is { } item) return item;
        return null;
    }

    /// <summary>
    /// On a pane's bar, where a drag starts: its buttons too, so the whole bar is easy to catch.
    /// A press that doesn't move still clicks the button; one that moves takes the pointer, so it doesn't.
    /// </summary>
    private bool IsOnBar(Visual? source)
    {
        for (var at = source; at is not null && at != this; at = at.GetVisualParent())
            if (at is Control { Name: ReferenceItemView.PaneBarName }) return true;
        return false;
    }
}
