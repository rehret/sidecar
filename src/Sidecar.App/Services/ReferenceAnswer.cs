namespace Sidecar.App.Services;

/// <summary>How the form for a reference item was filled in.</summary>
/// <param name="Choice">Which of the form's choices it becomes.</param>
/// <param name="Group">Null for none, and when the form didn't let it be changed.</param>
public sealed record ReferenceAnswer(int Choice, string Title, string? Group, string? Source)
{
    /// <summary>Keeps what was highlighted.</summary>
    public bool KeepsText { get; init; } = true;
}
