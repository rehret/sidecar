namespace Sidecar.App.ViewModels.Reference;

/// <summary>A place in a <see cref="PaneLayout{T}"/>: one pane, or a split holding several.</summary>
public abstract class PaneNode<T> where T : class
{
    /// <summary>The split it's in; null at the top.</summary>
    public PaneSplit<T>? Parent { get; internal set; }
}
