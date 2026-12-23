namespace Sidecar.Core.Lists.Goals;

public sealed record ListLink(string? Title, string Url)
{
    /// <summary>The name it was found by and the site that was for, when it wasn't written down.</summary>
    public (string Name, string? Site)? Found { get; init; }

    public string Label => string.IsNullOrWhiteSpace(Title) ? Url : Title;
}
