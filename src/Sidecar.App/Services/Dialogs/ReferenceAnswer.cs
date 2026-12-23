namespace Sidecar.App.Services.Dialogs;

/// <summary>How the form for a reference item was filled in.</summary>
/// <param name="Choice">Which of the form's choices it becomes.</param>
/// <param name="Group">Null for none, and when the form didn't let it be changed.</param>
public sealed record ReferenceAnswer(int Choice, string Title, string? Group, string? Source)
{
    /// <summary>A web page's address, when the form asked for it.</summary>
    public string? Url { get; init; }

    /// <summary>All its tags, or null when they weren't changed.</summary>
    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>Keeps what was highlighted.</summary>
    public bool KeepsText { get; init; } = true;
}
