namespace Sidecar.Core.Config;

/// <summary>The contents of one game's game.yaml.</summary>
public sealed class GameConfig
{
    public string Name { get; set; } = "";

    /// <summary>Reserved for detecting the running game later; unused in version 1.</summary>
    public string? Process { get; set; }

    public List<PageConfig> Pages { get; set; } = [];
    public List<AppConfig> Apps { get; set; } = [];

    /// <summary>Sites that names can be looked up on. The first is used.</summary>
    public List<LookupConfig> Lookup { get; set; } = [];
}

public sealed class PageConfig
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";

    /// <summary>The id of a reference card that's pinned here. One that isn't a web page has no address.</summary>
    public string? Card { get; set; }
}

public sealed class AppConfig
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public List<string> Args { get; set; } = [];
    public bool Autostart { get; set; }
}
