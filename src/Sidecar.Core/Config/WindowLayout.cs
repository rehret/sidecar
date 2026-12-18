using System.Text.Json;

namespace Sidecar.Core.Config;

/// <summary>
/// How the window was left: size, and which side panels are open. Kept in window.json beside
/// settings.yaml; it's state rather than a setting, so a missing or broken file just means the defaults.
/// </summary>
public sealed record WindowLayout
{
    public const double SidebarWidth = 232, MinPageWidth = 320, MinNotesWidth = 280, MinWidth = 860, MinHeight = 500;

    public double Width { get; init; } = 1500;
    public double Height { get; init; } = 950;
    public bool Maximized { get; init; }
    public bool SidebarOpen { get; init; } = true;
    public bool NotesOpen { get; init; } = true;
    public double NotesWidth { get; init; } = 420;

    public static string PathFor(SettingsStore settings) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settings.Path))!, "window.json");

    public static WindowLayout Load(string path)
    {
        try { return (JsonSerializer.Deserialize<WindowLayout>(File.ReadAllText(path)) ?? new WindowLayout()).Usable(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new WindowLayout(); }
    }

    /// <summary>Saves, or silently doesn't: losing the window size isn't worth a message while closing.</summary>
    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Sizes that fit: the notes never squeeze the page out of the window.</summary>
    private WindowLayout Usable()
    {
        var width = Math.Max(Width, MinWidth);
        return this with
        {
            Width = width,
            Height = Math.Max(Height, MinHeight),
            NotesWidth = Math.Clamp(NotesWidth, MinNotesWidth, Math.Max(MinNotesWidth, width - SidebarWidth - MinPageWidth)),
        };
    }
}
