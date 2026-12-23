using Sidecar.Core.Reference;

namespace Sidecar.App.Services.Dialogs;

/// <summary>What the form for a reference item opens with.</summary>
/// <param name="Choices">What was copied can become any of these. None when an item that's there is changed.</param>
/// <param name="Groups">The groups there are, to pick from.</param>
/// <param name="Note">Something worth knowing first, such as that the page is there already.</param>
public sealed record ReferenceForm(string Heading, IReadOnlyList<PasteChoice> Choices, string Title, string Group, string? Source, IReadOnlyList<string> Groups, string? Note = null)
{
    /// <summary>False for an item in several groups, which can't be changed yet.</summary>
    public bool CanGroup { get; init; } = true;

    /// <summary>The tags it has, or the ones in view for a new one.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>The tags there are, to pick from.</summary>
    public IReadOnlyList<string> AllTags { get; init; } = [];

    /// <summary>A web page is its own source.</summary>
    public bool HasSource { get; init; } = true;

    /// <summary>The address of a web page that's there, which can be changed.</summary>
    public string? Url { get; init; }

    /// <summary>What was highlighted on the page, which can be kept with it.</summary>
    public string? Highlighted { get; init; }
}
