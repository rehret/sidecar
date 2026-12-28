namespace Sidecar.App.ViewModels.Settings;

/// <summary>The games an extension was set to run in: game folders, or null for every game.</summary>
public sealed record ChosenGames(List<string>? Games);
