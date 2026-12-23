namespace Sidecar.App.Services.Dialogs;

/// <summary>What a goal is called.</summary>
/// <param name="Lookup">The name it's looked up by. Empty for its title.</param>
public sealed record GoalAnswer(string Title, string Lookup);
