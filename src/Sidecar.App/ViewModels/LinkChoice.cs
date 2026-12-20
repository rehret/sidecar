namespace Sidecar.App.ViewModels;

/// <summary>What "[[" offers in the notes editor.</summary>
/// <param name="Text">What goes between the brackets.</param>
/// <param name="Kind">"note", "card" or "goal".</param>
public sealed record LinkChoice(string Name, string Text, string Kind, IReadOnlyList<string>? Headings);
