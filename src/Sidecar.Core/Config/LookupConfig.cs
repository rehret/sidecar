namespace Sidecar.Core.Config;

/// <summary>An address that finds the page for a name, such as a wiki's search.</summary>
public sealed class LookupConfig
{
    public const string Place = "{name}";
    internal const string Wanted = $"the address has to start with http:// or https://, with {Place} where the name goes.";

    public string Name { get; set; } = "";
    public string Url { get; set; } = "";

    /// <summary>Whether an address is at this site.</summary>
    public bool IsAt(string url) => Uri.TryCreate(url, UriKind.Absolute, out var at) && Uri.TryCreate(Url.Replace(Place, "x"), UriKind.Absolute, out var here)
        && string.Equals(HostOf(at), HostOf(here), StringComparison.OrdinalIgnoreCase);

    private static string HostOf(Uri address) => address.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? address.Host[4..] : address.Host;

    public static bool IsUsable(string url) => url.Split(Place).Length == 2 && GameLibrary.IsWebUrl(url.Replace(Place, "x"))
        && new Uri(url.Replace(Place, "x")).Host.Length > 0 && url.IndexOf(Place, StringComparison.Ordinal) >= url.IndexOf("://", StringComparison.Ordinal) + 3;
}
