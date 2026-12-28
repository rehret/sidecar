using Sidecar.Core.Extensions;

namespace Sidecar.Core.Config;

/// <summary>Machine-level settings in %APPDATA%\Sidecar\settings.yaml: where the config folder is, and the browser extensions.</summary>
public sealed class AppSettings
{
    public string? ConfigFolder { get; set; }

    /// <summary>Browser extensions, in the order they're listed.</summary>
    public List<ExtensionConfig> Extensions { get; set; } = [];

    /// <summary>Sidecar downloads new versions by itself; otherwise it says one is available and waits for a click.</summary>
    public bool DownloadUpdates { get; set; }

    /// <summary>Store extensions are updated when Sidecar starts.</summary>
    public bool UpdateExtensions { get; set; }

    public static string SettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sidecar");

    public static string SettingsPath => Path.Combine(SettingsFolder, "settings.yaml");

    public static string DefaultConfigFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Sidecar");

    /// <summary>Pinned so logins survive rebuilds; WebView2's default puts the profile beside the program.
    /// WebView2's own variable still wins, so a test run can keep away from the real profile.</summary>
    public static string BrowserProfileFolder =>
        Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER") is { Length: > 0 } folder ? folder : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sidecar", "WebView2");

    /// <summary>Where a note's unsaved text goes when the note's own folder is gone or can't be written.</summary>
    public static string RescuedNotesFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sidecar", "Rescued notes");

    public string EffectiveConfigFolder => string.IsNullOrWhiteSpace(ConfigFolder) ? DefaultConfigFolder : ConfigFolder!;
}
