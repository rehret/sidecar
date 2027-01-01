namespace Sidecar.App.ViewModels.Reference;

/// <summary>
/// Things open together, arranged as panes: each split into columns or rows, nested as deep as they're dropped.
/// A split left with one pane folds away, so the tree stays as simple as what's on screen.
/// </summary>
public sealed class PaneLayout<T> where T : class
{
    private const double EdgeShare = 0.25;   // how far in from an edge a drop still lands on it

    /// <summary>The whole arrangement; null when nothing is open.</summary>
    public PaneNode<T>? Root { get; private set; }

    /// <summary>Panes were added, moved, replaced or closed. Not raised for shares changed by dragging a divider.</summary>
    public event Action? Changed;

    /// <summary>Every pane, left to right and top to bottom.</summary>
    public IReadOnlyList<ItemPane<T>> Panes => Root is null ? [] : PanesIn(Root).ToList();

    public ItemPane<T>? Find(T item) => Panes.FirstOrDefault(p => EqualityComparer<T>.Default.Equals(p.Item, item));

    /// <summary>One pane with this in it, and nothing else.</summary>
    public ItemPane<T> Start(T item)
    {
        var pane = new ItemPane<T>(item);
        Root = pane;
        Changed?.Invoke();
        return pane;
    }

    public void Clear()
    {
        Root = null;
        Changed?.Invoke();
    }

    /// <summary>A new column at the right of everything, as wide as the average column there; the only pane when nothing is open.</summary>
    public ItemPane<T> AddRight(T item)
    {
        if (Root is null) return Start(item);
        var pane = new ItemPane<T>(item);
        if (Root is not PaneSplit<T> { Direction: SplitDirection.Columns } columns)
        {
            columns = new PaneSplit<T>(SplitDirection.Columns);
            var old = Root;
            columns.Children.Add(old);
            columns.Weights.Add(1);
            old.Parent = columns;
            Root = columns;
        }
        columns.Weights.Add(columns.Weights.Average());
        columns.Children.Add(pane);
        pane.Parent = columns;
        Changed?.Invoke();
        return pane;
    }

    /// <summary>A new pane on one edge of another, which gives it half its room.</summary>
    public ItemPane<T> Split(ItemPane<T> target, T item, PaneEdge edge)
    {
        var pane = new ItemPane<T>(item);
        Insert(pane, target, edge);
        Changed?.Invoke();
        return pane;
    }

    /// <summary>Takes a pane from where it is and puts it on one edge of another.</summary>
    public void Move(ItemPane<T> pane, ItemPane<T> target, PaneEdge edge)
    {
        if (pane == target) return;
        Detach(pane);
        Insert(pane, target, edge);
        Changed?.Invoke();
    }

    /// <summary>Shows something else in a pane, in the same place.</summary>
    public void Replace(ItemPane<T> pane, T item)
    {
        pane.Item = item;
        Changed?.Invoke();
    }

    /// <summary>Closes a pane. Its room goes to the rest.</summary>
    public void Remove(ItemPane<T> pane)
    {
        if (!Panes.Contains(pane)) return;
        Detach(pane);
        Changed?.Invoke();
    }

    /// <summary>Keeps the shares a divider was dragged to.</summary>
    public void SetWeights(PaneSplit<T> split, IReadOnlyList<double> weights)
    {
        if (weights.Count != split.Children.Count) return;
        split.Weights.Clear();
        split.Weights.AddRange(weights);
    }

    /// <summary>The edge a drop at this point lands on, or null in the middle, which is no target.</summary>
    public static PaneEdge? EdgeAt(double width, double height, double x, double y)
    {
        if (width <= 0 || height <= 0) return null;
        (double Share, PaneEdge Edge)[] distances = [(x / width, PaneEdge.Left), ((width - x) / width, PaneEdge.Right), (y / height, PaneEdge.Top), ((height - y) / height, PaneEdge.Bottom)];
        var nearest = distances.MinBy(d => d.Share);
        return nearest.Share <= EdgeShare ? nearest.Edge : null;
    }

    private static IEnumerable<ItemPane<T>> PanesIn(PaneNode<T> node) => node switch
    {
        ItemPane<T> pane => [pane],
        PaneSplit<T> split => split.Children.SelectMany(PanesIn),
        _ => [],
    };

    private void Insert(ItemPane<T> pane, ItemPane<T> target, PaneEdge edge)
    {
        var direction = edge is PaneEdge.Left or PaneEdge.Right ? SplitDirection.Columns : SplitDirection.Rows;
        var before = edge is PaneEdge.Left or PaneEdge.Top;
        if (target.Parent is { } parent && parent.Direction == direction)
        {
            var at = parent.Children.IndexOf(target);
            var half = parent.Weights[at] / 2;
            parent.Weights[at] = half;
            var place = before ? at : at + 1;
            parent.Children.Insert(place, pane);
            parent.Weights.Insert(place, half);
            pane.Parent = parent;
            return;
        }
        var split = new PaneSplit<T>(direction);
        ReplaceNode(target, split);
        foreach (var child in before ? new[] { pane, target } : [target, pane])
        {
            split.Children.Add(child);
            split.Weights.Add(1);
            child.Parent = split;
        }
    }

    /// <summary>Takes a pane out of the tree; a split left with one place hands that place to its own parent.</summary>
    private void Detach(ItemPane<T> pane)
    {
        if (pane.Parent is not { } parent)
        {
            if (Root == pane) Root = null;
            return;
        }
        var at = parent.Children.IndexOf(pane);
        parent.Children.RemoveAt(at);
        parent.Weights.RemoveAt(at);
        pane.Parent = null;
        if (parent.Children.Count != 1) return;
        var only = parent.Children[0];
        if (parent.Parent is { } grandparent && only is PaneSplit<T> inner && inner.Direction == grandparent.Direction)
        {
            // [A | [[C | D]]] is [A | C | D]: the inner split's places join the one around it, sharing its room.
            var place = grandparent.Children.IndexOf(parent);
            var room = grandparent.Weights[place];
            var total = inner.Weights.Sum();
            grandparent.Children.RemoveAt(place);
            grandparent.Weights.RemoveAt(place);
            for (var i = 0; i < inner.Children.Count; i++)
            {
                grandparent.Children.Insert(place + i, inner.Children[i]);
                grandparent.Weights.Insert(place + i, room * inner.Weights[i] / total);
                inner.Children[i].Parent = grandparent;
            }
            return;
        }
        ReplaceNode(parent, only);
    }

    /// <summary>Puts one node where another was, with its share of the room.</summary>
    private void ReplaceNode(PaneNode<T> old, PaneNode<T> replacement)
    {
        if (old.Parent is { } parent)
        {
            parent.Children[parent.Children.IndexOf(old)] = replacement;
            replacement.Parent = parent;
        }
        else
        {
            Root = replacement;
            replacement.Parent = null;
        }
        old.Parent = null;
    }
}
