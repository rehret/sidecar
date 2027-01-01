namespace Sidecar.App.ViewModels.Reference;

/// <summary>Two or more places side by side or one above the other, each with its share of the room.</summary>
public sealed class PaneSplit<T>(SplitDirection direction) : PaneNode<T> where T : class
{
    public SplitDirection Direction { get; } = direction;

    public List<PaneNode<T>> Children { get; } = [];

    /// <summary>Each child's share of the room, in the same order; only their proportions count.</summary>
    public List<double> Weights { get; } = [];
}
