namespace Sidecar.App.ViewModels.Messages;

/// <summary>A list should open, with one of its goals opened up if given.</summary>
public sealed record ListWanted(string File, string? Title = null);
