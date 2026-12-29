using System.IO.Compression;
using System.Text;
using Sidecar.Core.Sharing;

namespace Sidecar.Core.Tests.Sharing;

public sealed class GameShareTests : IDisposable
{
    private readonly SharingGames games = new();
    public void Dispose() => games.Dispose();

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    private void MakeMyGame()
    {
        SharingGames.Put(Path.Combine(games.MyGame(), "game.yaml"), """
            name: Destiny 2
            process: destiny2.exe
            pages:
              - title: DIM
                url: https://app.destinyitemmanager.com
            lookup:
              - name: light.gg
                url: https://www.light.gg/db/all?f=12({name})
            apps:
              - name: Discord
                path: C:\Discord\Update.exe
                autostart: true
            """);
        SharingGames.Put(Path.Combine(games.MyGame(), "lists", "exotics.yaml"), """
            name: Exotics
            entries:
              - title: Ascendant Punch
                notes: my own thought
                links:
                  - url: https://guide.example/punch
            """);
        SharingGames.Put(Path.Combine(games.MyGame(), "reference.yaml"), """
            items:
              - title: Builds
                url: https://builders.example
                added: 2026-12-28
                notes: for me only
              - title: Vesper's Host Message Puzzles
                url: https://puzzles.example
                added: 2026-12-28
              - title: Item Sources
                file: Item Sources.md
            """);
        SharingGames.Put(Path.Combine(games.MyGame(), "reference", "Item Sources.md"), "Drops: ![](pictures/2026-12-28-1.png)");
        SharingGames.Put(Path.Combine(games.MyGame(), "reference", "pictures", "2026-12-28-1.png"), Png);
        SharingGames.Put(Path.Combine(games.MyGame(), "playthroughs", "main", "progress.yaml"), "entries: []");
        SharingGames.Put(Path.Combine(games.MyGame(), "notes", "Raid.md"), "Bring snacks");
        SharingGames.Put(Path.Combine(games.MyGame(), "icon.png"), Png);
    }

    private Dictionary<string, string> Contents()
    {
        using var zip = ZipFile.OpenRead(games.File);
        return zip.Entries.ToDictionary(e => e.FullName, e => { using var r = new StreamReader(e.Open(), Encoding.UTF8); return r.ReadToEnd(); });
    }

    [Fact]
    public void The_game_offers_its_setup_and_notes_but_never_apps_or_playthroughs()
    {
        MakeMyGame();

        var parts = GameShare.Read(games.MyGame(), [new SharedExtension("ddkjiahejlhfcafbddmgiahcphecmpfh", "uBlock Origin Lite")]).Parts;

        Assert.Equal([SharePartKind.Pages, SharePartKind.Lookups, SharePartKind.Pictures, SharePartKind.Lists, SharePartKind.Reference, SharePartKind.Notes, SharePartKind.Extensions], parts.Select(p => p.Kind));
        Assert.Equal(["Builds", "Item Sources", "Vesper's Host Message Puzzles"], parts.Single(p => p.Kind == SharePartKind.Reference).Items.Select(i => i.Label).Order());
        Assert.False(parts.Single(p => p.Kind == SharePartKind.Notes).StartsChosen);   // notes are the owner's own
        Assert.True(parts.Single(p => p.Kind == SharePartKind.Lists).StartsChosen);
    }

    [Fact]
    public void The_file_holds_what_was_ticked_without_apps_the_owners_notes_or_dates()
    {
        MakeMyGame();
        var share = GameShare.Read(games.MyGame(), [new SharedExtension("ddkjiahejlhfcafbddmgiahcphecmpfh", "uBlock Origin Lite")]);
        var vesper = share.Parts.Single(p => p.Kind == SharePartKind.Reference).Items.Single(i => i.Label.StartsWith("Vesper"));

        share.Write(games.File, share.Parts.Where(p => p.Kind != SharePartKind.Notes).SelectMany(p => p.Items).Where(i => i != vesper).ToList());

        var files = Contents();
        Assert.Equal(["game.yaml", "icon.png", "lists/exotics.yaml", "reference.yaml", "reference/Item Sources.md", "reference/pictures/2026-12-28-1.png", "share.yaml"], files.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("apps", files["game.yaml"]);
        Assert.Contains("https://app.destinyitemmanager.com", files["game.yaml"]);
        Assert.DoesNotContain("my own thought", files["lists/exotics.yaml"]);
        Assert.Contains("https://guide.example/punch", files["lists/exotics.yaml"]);
        Assert.DoesNotContain("for me only", files["reference.yaml"]);
        Assert.DoesNotContain("added", files["reference.yaml"]);
        Assert.DoesNotContain("puzzles.example", files["reference.yaml"]);
        Assert.Contains("format: 1", files["share.yaml"]);
        Assert.Contains("ddkjiahejlhfcafbddmgiahcphecmpfh", files["share.yaml"]);
        Assert.Contains("process: destiny2.exe", files["share.yaml"]);
    }

    [Fact]
    public void Pages_and_look_up_sites_left_unticked_are_taken_out_of_game_yaml()
    {
        MakeMyGame();
        var share = GameShare.Read(games.MyGame(), []);

        share.Write(games.File, share.Parts.Where(p => p.Kind == SharePartKind.Lists).SelectMany(p => p.Items).ToList());

        var files = Contents();
        Assert.DoesNotContain("pages", files["game.yaml"]);
        Assert.DoesNotContain("lookup", files["game.yaml"]);
        Assert.Contains("name: Destiny 2", files["game.yaml"]);
        Assert.Contains("- lists", files["share.yaml"]);
        Assert.DoesNotContain("- pages", files["share.yaml"]);
    }
}
