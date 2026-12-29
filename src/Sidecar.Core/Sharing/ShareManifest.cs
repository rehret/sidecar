using Sidecar.Core.Yaml;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Sidecar.Core.Sharing;

/// <summary>
/// share.yaml in a shared game file: the format, the game's name, the parts inside and the store extensions.
/// Format 1 is read by every Sidecar from now on; it goes up only for a change an older Sidecar would misread.
/// Parts and keys a Sidecar doesn't know are skipped, not refused.
/// </summary>
public sealed class ShareManifest
{
    public const string FileName = "share.yaml";

    /// <summary>The newest format this Sidecar reads and the one it writes.</summary>
    public const int CurrentFormat = 1;

    public int Format { get; set; }
    public string Name { get; set; } = "";
    public string? Process { get; set; }
    public List<string> Parts { get; set; } = [];
    public List<ManifestExtension> Extensions { get; set; } = [];

    /// <summary>An extension as share.yaml has it.</summary>
    public sealed class ManifestExtension
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
    }

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private static readonly ISerializer Serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull | DefaultValuesHandling.OmitEmptyCollections)
        .Build();

    /// <summary>The kinds named in Parts that this Sidecar knows.</summary>
    public IReadOnlyList<SharePartKind> KnownParts =>
        Parts.Select(KindOf).OfType<SharePartKind>().Distinct().ToList();

    /// <summary>The parts named that this Sidecar doesn't know, from a newer one.</summary>
    public IReadOnlyList<string> UnknownParts => Parts.Where(p => KindOf(p) is null).ToList();

    public IReadOnlyList<SharedExtension> SharedExtensions =>
        Extensions.Where(e => e.Id is not null && Core.Extensions.StoreLink.ReadId(e.Id.Trim()) == e.Id.Trim()).Select(e => new SharedExtension(e.Id.Trim(), string.IsNullOrWhiteSpace(e.Name) ? e.Id.Trim() : e.Name.Trim())).ToList();

    public static string NameOf(SharePartKind kind) => kind.ToString().ToLowerInvariant();

    private static SharePartKind? KindOf(string part) =>
        Enum.GetValues<SharePartKind>().Cast<SharePartKind?>().FirstOrDefault(k => NameOf(k!.Value) == part?.Trim().ToLowerInvariant());

    /// <summary>Reads share.yaml. Throws <see cref="SharedGameException"/> when it isn't one, or is from a newer format.</summary>
    public static ShareManifest Parse(string yaml)
    {
        ShareManifest? manifest;
        try { manifest = YamlFile.Read(() => Deserializer.Deserialize<ShareManifest?>(yaml)); }
        catch (YamlException) { throw new SharedGameException("This file isn't a shared game Sidecar can read: its share.yaml has a mistake in it."); }
        if (manifest is null || manifest.Format < 1) throw new SharedGameException("This file isn't a shared game: its share.yaml doesn't say which format it is.");
        if (manifest.Format > CurrentFormat) throw new SharedGameException("This was shared from a newer Sidecar. Update to open it.");
        manifest.Parts ??= [];
        manifest.Extensions = (manifest.Extensions ?? []).Where(e => e is not null).ToList();
        manifest.Name = manifest.Name?.Trim() ?? "";
        return manifest;
    }

    public string Write() => Serializer.Serialize(this);
}
