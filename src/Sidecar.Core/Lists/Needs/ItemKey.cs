using Sidecar.Core.Lists.Goals;

namespace Sidecar.Core.Lists.Needs;

/// <summary>Which thing is needed or had: a name that's one thing across the game, or a part that belongs to one goal.</summary>
/// <param name="List">The file name of the goal's list. Only for a part, like Goal.</param>
public sealed record ItemKey(string Name, string? List = null, string? Goal = null)
{
    public bool IsPart => Goal is not null;

    /// <summary>How it's compared. Names.Key leaves no line breaks, so a part never reads as a name.</summary>
    public string Key => Goal is null ? Names.Key(Name) : $"{List!.ToLowerInvariant()}\n{Names.Key(Goal)}\n{Names.Key(Name)}";

    /// <summary>A name like "Blueprint" says little without its goal.</summary>
    public string Label => Goal is null ? Name : $"{Goal}: {Name}";

    /// <summary>The same for reading only, without saying the goal twice: "Scout Blueprint" of "Scout" has it already.</summary>
    public string Shown => Goal is not null && Names.Key(Name).StartsWith(Names.Key(Goal) + " ", StringComparison.Ordinal) ? Name : Label;

    public static implicit operator ItemKey(string name) => new(name);
    public bool Equals(ItemKey? other) => other is not null && Key == other.Key;
    public override int GetHashCode() => Key.GetHashCode();
}
