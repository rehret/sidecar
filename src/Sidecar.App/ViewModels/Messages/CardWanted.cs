namespace Sidecar.App.ViewModels.Messages;

/// <summary>A card's own page should open.</summary>
/// <param name="OrElse">What to open when there's no such card.</param>
public sealed record CardWanted(string Id, ListWanted? OrElse = null);
