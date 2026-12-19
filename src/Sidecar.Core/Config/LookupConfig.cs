namespace Sidecar.Core.Config;

/// <summary>An address that finds the page for a name, such as a wiki's search.</summary>
public sealed class LookupConfig
{
    public const string Place = "{name}";
    internal const string Wanted = $"the address has to start with http:// or https://, with {Place} where the name goes.";

    public string Name { get; set; } = "";
    public string Url { get; set; } = "";

    public static bool IsUsable(string url) => url.Split(Place).Length == 2 && GameLibrary.IsWebUrl(url.Replace(Place, "x"))
        && new Uri(url.Replace(Place, "x")).Host.Length > 0 && url.IndexOf(Place, StringComparison.Ordinal) >= url.IndexOf("://", StringComparison.Ordinal) + 3;
}
