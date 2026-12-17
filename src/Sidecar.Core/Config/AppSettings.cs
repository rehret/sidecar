namespace Sidecar.Core.Config;

/// <summary>Machine-level settings in %APPDATA%\Sidecar\settings.yaml: where the config folder is.</summary>
public sealed class AppSettings
{
    public string? ConfigFolder { get; set; }

    public static string SettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sidecar");

    public static string SettingsPath => Path.Combine(SettingsFolder, "settings.yaml");

    public static string DefaultConfigFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Sidecar");

    /// <summary>Pinned so logins survive rebuilds; WebView2's default puts the profile beside the program.</summary>
    public static string BrowserProfileFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sidecar", "WebView2");

    public string EffectiveConfigFolder => string.IsNullOrWhiteSpace(ConfigFolder) ? DefaultConfigFolder : ConfigFolder!;
}
