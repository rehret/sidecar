namespace Sidecar.Core.Lists;

public sealed record ListLink(string? Title, string Url)
{
    public string Label => string.IsNullOrWhiteSpace(Title) ? Url : Title;
}
