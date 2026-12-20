using System.Text.Json.Serialization;

namespace Sidecar.App.ViewModels;

/// <summary>What "[[" offers in the notes editor.</summary>
/// <param name="Text">What goes between the brackets.</param>
/// <param name="Kind">"note", "card" or "goal".</param>
public sealed record LinkChoice(string Name, string Text, string Kind, IReadOnlyList<string>? Headings)
{
    /// <summary>It can be linked to but isn't offered: a goal that's called the same as its card.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Hidden { get; init; }
}
