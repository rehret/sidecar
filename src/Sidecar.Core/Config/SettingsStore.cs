using Sidecar.Core.Yaml;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Sidecar.Core.Config;

/// <summary>Reads and writes settings.yaml. The path is a parameter so tests don't touch %APPDATA%.</summary>
public sealed class SettingsStore(string path)
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public static SettingsStore ForCurrentUser() => new(AppSettings.SettingsPath);

    public string Path => path;

    /// <summary>The settings, or defaults when the file is missing or unreadable (the error is returned so the window can show it).</summary>
    public (AppSettings Settings, string? Error) Load()
    {
        if (!File.Exists(path)) return (new AppSettings(), null);
        try { return (YamlFile.Read(() => Deserializer.Deserialize<AppSettings?>(File.ReadAllText(path))) ?? new AppSettings(), null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or YamlDotNet.Core.YamlException)
        {
            return (new AppSettings(), $"Couldn't read {path}: {e.Message}");
        }
    }

    public void SaveConfigFolder(string folder) => YamlFile.Edit(path, p => p.Set(["configFolder"], folder));
}
