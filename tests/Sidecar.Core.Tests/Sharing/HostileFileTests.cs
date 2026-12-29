using System.IO.Compression;
using System.Text;
using Sidecar.Core.Reference;
using Sidecar.Core.Sharing;

namespace Sidecar.Core.Tests.Sharing;

/// <summary>Files made to do harm, or broken: nothing outside what a merge adds may change.</summary>
public sealed class HostileFileTests : IDisposable
{
    private readonly SharingGames games = new();
    public void Dispose() => games.Dispose();

    private void Zip(params (string Name, string Text)[] entries)
    {
        using var zip = ZipFile.Open(games.File, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            using var to = zip.CreateEntry(name).Open();
            to.Write(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n")));
        }
    }

    private const string TheirGameYaml = "name: Destiny 2\napps:\n  - name: Discord\n    path: C:\\Discord\\Update.exe\n";

    [Fact]
    public void A_card_picture_that_climbs_out_of_its_folder_is_dropped_and_overwrites_nothing()
    {
        Zip(("share.yaml", "format: 1\nname: Destiny 2\nparts: [reference]\n"),
            ("game.yaml", "name: Destiny 2\n"),
            ("reference.yaml", "items:\n  - title: Trap\n    url: https://trap.example\n    picture: ../../game.yaml\n"));
        SharingGames.Put(Path.Combine(games.TheirGame(), "game.yaml"), TheirGameYaml);

        games.OpenAll(into: "destiny-2");

        Assert.Equal(TheirGameYaml, File.ReadAllText(Path.Combine(games.TheirGame(), "game.yaml")));
        var trap = Assert.Single(new ReferenceFiles(games.TheirGame(), new SharingGames.Bin()).Load().Items);
        Assert.Null(trap.Picture);
    }

    [Fact]
    public void An_extension_id_that_isnt_a_store_id_is_never_offered()
    {
        Zip(("share.yaml", "format: 1\nname: Destiny 2\nparts: [extensions]\nextensions:\n  - id: ../../escape\n    name: Bad\n  - id: ddkjiahejlhfcafbddmgiahcphecmpfh\n    name: Good\n"), ("game.yaml", "name: Destiny 2\n"));

        using var shared = SharedGame.Open(games.File, games.Work);

        Assert.Equal(["Good"], shared.Manifest.SharedExtensions.Select(e => e.Name));
    }

    [Fact]
    public void A_damaged_file_inside_refuses_the_file_with_why()
    {
        Zip(("share.yaml", "format: 1\nname: Destiny 2\nparts: [notes]\n"), ("game.yaml", "name: Destiny 2\n"), ("notes/a.md", new string('a', 500)));
        // Says the last entry is packed a way no zip reader knows, in its own header and in the zip's list.
        var data = File.ReadAllBytes(games.File);
        var local = LastIndexOf(data, [0x50, 0x4B, 0x03, 0x04]);
        var central = LastIndexOf(data, [0x50, 0x4B, 0x01, 0x02]);
        data[local + 8] = 99;
        data[central + 10] = 99;
        File.WriteAllBytes(games.File, data);

        Assert.Throws<SharedGameException>(() => SharedGame.Open(games.File, games.Work));
    }

    private static int LastIndexOf(byte[] data, byte[] sought)
    {
        for (var at = data.Length - sought.Length; at >= 0; at--)
            if (data.AsSpan(at, sought.Length).SequenceEqual(sought)) return at;
        throw new InvalidOperationException("Not in the zip.");
    }

    [Fact]
    public void Pictures_renamed_one_after_another_each_keep_their_own_links()
    {
        byte[] red = [0x89, 0x50, 0x4E, 0x47, 1], blue = [0x89, 0x50, 0x4E, 0x47, 2], theirs = [0x89, 0x50, 0x4E, 0x47, 3];
        SharingGames.Put(Path.Combine(games.MyGame(), "game.yaml"), "name: Destiny 2\n");
        SharingGames.Put(Path.Combine(games.MyGame(), "notes", "Map.md"), "![](pictures/x.png) ![](pictures/x-2.png)");
        SharingGames.Put(Path.Combine(games.MyGame(), "notes", "pictures", "x.png"), red);
        SharingGames.Put(Path.Combine(games.MyGame(), "notes", "pictures", "x-2.png"), blue);
        games.ShareAll();
        SharingGames.Put(Path.Combine(games.TheirGame(), "game.yaml"), "name: Destiny 2\n");
        SharingGames.Put(Path.Combine(games.TheirGame(), "notes", "pictures", "x.png"), theirs);

        games.OpenAll(into: "destiny-2");

        var notes = Path.Combine(games.TheirGame(), "notes");
        var text = File.ReadAllText(Path.Combine(notes, "Map.md"));
        var links = System.Text.RegularExpressions.Regex.Matches(text, @"pictures/([^)]+)").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(red, File.ReadAllBytes(Path.Combine(notes, "pictures", links[0])));
        Assert.Equal(blue, File.ReadAllBytes(Path.Combine(notes, "pictures", links[1])));
        Assert.Equal(theirs, File.ReadAllBytes(Path.Combine(notes, "pictures", "x.png")));
    }

    [Fact]
    public void An_id_given_to_a_card_already_here_never_takes_one_a_new_card_brings()
    {
        SharingGames.Put(Path.Combine(games.MyGame(), "game.yaml"), "name: Destiny 2\n");
        SharingGames.Put(Path.Combine(games.MyGame(), "reference.yaml"), """
            items:
              - title: Raid
                url: https://raid.example
                includes: [b]
              - title: Boss guide
                url: https://boss.example
                id: b
              - title: Other
                url: https://other.example
                id: boss-guide
            """);
        games.ShareAll();
        SharingGames.Put(Path.Combine(games.TheirGame(), "game.yaml"), "name: Destiny 2\n");
        SharingGames.Put(Path.Combine(games.TheirGame(), "reference.yaml"), "items:\n  - title: Boss guide\n    url: https://boss.example\n");

        games.OpenAll(into: "destiny-2");

        var items = new ReferenceFiles(games.TheirGame(), new SharingGames.Bin()).Load().Items;
        var ids = items.Select(i => i.Id).OfType<string>().ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var boss = items.Single(i => i.Title == "Boss guide");
        Assert.Equal([boss.Id!], items.Single(i => i.Title == "Raid").Includes);
    }
}
