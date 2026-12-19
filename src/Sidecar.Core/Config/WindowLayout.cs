using System.Text;
using System.Text.Json;
using Sidecar.Core.IO;

namespace Sidecar.Core.Config;

/// <summary>
/// How the window was left: size, which side panels are open, and the game. Kept in window.json beside
/// settings.yaml; it's state rather than a setting, so a missing or broken file just means the defaults.
/// </summary>
public sealed record WindowLayout
{
    public const double SidebarWidth = 232, MinPageWidth = 320, MinNotesWidth = 280, SplitterWidth = 5, MinWidth = 860, MinHeight = 500, MaxSize = 10000;

    public double Width { get; init; } = 1500;
    public double Height { get; init; } = 950;
    public bool Maximized { get; init; }

    /// <summary>The window's top left corner, in screen pixels. Null until it has been somewhere.</summary>
    public int? X { get; init; }
    public int? Y { get; init; }
    public bool SidebarOpen { get; init; } = true;
    public bool NotesOpen { get; init; } = true;
    public double NotesWidth { get; init; } = 420;

    /// <summary>Folder of the game that was open, to open again next time.</summary>
    public string? LastGame { get; init; }

    /// <summary>The playthrough last used in each game, by folder.</summary>
    public IReadOnlyDictionary<string, string>? Playthroughs { get; init; }

    /// <summary>What each game's reference cards are under headings by, by folder.</summary>
    public IReadOnlyDictionary<string, string>? Sections { get; init; }

    /// <summary>Games, by folder, whose offer to look names up was turned down.</summary>
    public IReadOnlyList<string>? NoLookup { get; init; }

    /// <summary>When each playthrough was last played, by game folder and playthrough folder: "marathon/main".</summary>
    public IReadOnlyDictionary<string, PlayRecord>? Sessions { get; init; }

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
            TextFile.Write(path, JsonSerializer.Serialize(this), new TextFormat(new UTF8Encoding(false), "\n"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The width to draw the notes at: what was asked for, less whatever the window can't spare.
    /// NotesWidth keeps the wish, so the notes widen again when there's room.
    /// </summary>
    public double NotesWidthIn(double windowWidth) =>
        Math.Clamp(NotesWidth, MinNotesWidth, Math.Max(MinNotesWidth, windowWidth - (SidebarOpen ? SidebarWidth : 0) - MinPageWidth - SplitterWidth));

    /// <summary>
    /// The place to open at, or null to leave it to Windows: when there's none yet, or when a monitor is
    /// gone and too little of the top bar would be in view to drag the window back.
    /// </summary>
    public (int X, int Y)? PlaceOn(IEnumerable<(int X, int Y, int Width, int Height)> screens)
    {
        if (X is not { } x || Y is not { } y) return null;
        return screens.Any(s => Math.Min(x + (long)Width, s.X + s.Width) - Math.Max(x, s.X) >= 200 && y >= s.Y - 20 && y <= s.Y + s.Height - 40) ? (x, y) : null;
    }

    /// <summary>Real sizes, whatever the file says.</summary>
    private WindowLayout Usable() => this with
    {
        Width = Math.Clamp(Width, MinWidth, MaxSize),
        Height = Math.Clamp(Height, MinHeight, MaxSize),
        NotesWidth = Math.Clamp(NotesWidth, MinNotesWidth, MaxSize),
    };
}
