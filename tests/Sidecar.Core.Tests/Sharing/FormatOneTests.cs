using System.IO.Compression;
using System.Text;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Reference;
using Sidecar.Core.Sharing;

namespace Sidecar.Core.Tests.Sharing;

/// <summary>
/// A format 1 file written out by hand, as files people have sent will stay. Every Sidecar from now on has to open
/// it the same way; change this only by adding a sample for a new format beside it.
/// </summary>
public sealed class FormatOneTests : IDisposable
{
    private readonly SharingGames games = new();
    public void Dispose() => games.Dispose();

    private static readonly (string Name, string Text)[] Sample =
    [
        ("share.yaml", """
            format: 1
            name: Warframe
            process: Warframe.x64.exe
            parts:
            - pages
            - lookups
            - lists
            - terms
            - reference
            - notes
            - extensions
            extensions:
            - id: ddkjiahejlhfcafbddmgiahcphecmpfh
              name: uBlock Origin Lite
            """),
        ("game.yaml", """
            name: Warframe
            pages:
              - title: Wiki
                url: https://wiki.warframe.com
            lookup:
              - name: Wiki
                url: https://wiki.warframe.com/?search={name}
            """),
        ("lists/farming.yaml", """
            name: Farming
            entries:
              - title: Dante
                card: dante-infernal-symphony
                links:
                  - url: https://overframe.gg/build/638612/
                needs:
                  - name: Preparation
            """),
        ("terms.yaml", """
            terms:
              - name: Exilus Adapter
                url: https://wiki.warframe.com/w/Exilus_Warframe_Adapter
                site: Wiki
            """),
        ("reference.yaml", """
            items:
              - title: Dante build
                url: https://overframe.gg/build/638612/
                id: dante-infernal-symphony
              - title: Item Sources
                file: Item Sources.md
            """),
        ("reference/Item Sources.md", "Where things drop."),
        ("notes/Farming plan.md", "Steel Path first."),
    ];

    [Fact]
    public void A_format_1_file_opens_into_a_new_game_with_every_part()
    {
        using (var zip = ZipFile.Open(games.File, ZipArchiveMode.Create))
            foreach (var (name, text) in Sample)
            {
                using var to = zip.CreateEntry(name).Open();
                to.Write(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n")));
            }

        using var shared = SharedGame.Open(games.File, games.Work);
        var merge = new GameMerge(shared, games.Theirs, null, new SharingGames.Bin(), _ => false);
        var parts = merge.Parts;
        var folder = merge.Apply(parts.SelectMany(p => p.Items).ToList(), new DateOnly(2027, 1, 2));

        Assert.Empty(shared.LeftOut);
        Assert.Equal([SharePartKind.Pages, SharePartKind.Lookups, SharePartKind.Lists, SharePartKind.Terms, SharePartKind.Reference, SharePartKind.Notes, SharePartKind.Extensions], parts.Select(p => p.Kind));
        Assert.Equal("uBlock Origin Lite", parts.Single(p => p.Kind == SharePartKind.Extensions).Items.Single().Label);
        var game = games.TheirGame(folder);
        var config = ((ReadableGame)GameLibrary.LoadGame(game)).Config;
        Assert.Equal(("Warframe", "Warframe.x64.exe"), (config.Name, config.Process));
        Assert.Equal(["Wiki"], config.Pages.Select(p => p.Title));
        var dante = ListFiles.LoadList(Path.Combine(game, "lists", "farming.yaml"), true).Goals.Single();
        Assert.Equal("dante-infernal-symphony", dante.Card);
        Assert.Equal(["Dante build", "Item Sources"], new ReferenceFiles(game, new SharingGames.Bin()).Load().Items.Select(i => i.Name).Order());
        Assert.Equal("Where things drop.", File.ReadAllText(Path.Combine(game, "reference", "Item Sources.md")));
        Assert.Equal("Steel Path first.", File.ReadAllText(Path.Combine(game, "notes", "Farming plan.md")));
        Assert.Contains("Exilus_Warframe_Adapter", File.ReadAllText(Path.Combine(game, "terms.yaml")));
    }
}
