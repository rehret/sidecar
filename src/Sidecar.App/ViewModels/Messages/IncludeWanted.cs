using Sidecar.Core.Reference;

namespace Sidecar.App.ViewModels.Messages;

/// <summary>A card should be made part of a goal, or a goal part of it, asking which.</summary>
public sealed record IncludeWanted(ReferenceItem Card)
{
    /// <summary>Finishes once that's been asked and done. The lists set it when they take the message.</summary>
    public Task Done { get; set; } = Task.CompletedTask;
}
