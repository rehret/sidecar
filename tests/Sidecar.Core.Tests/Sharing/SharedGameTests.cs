using System.IO.Compression;
using System.Text;
using Sidecar.Core.Sharing;

namespace Sidecar.Core.Tests.Sharing;

public sealed class SharedGameTests : IDisposable
{
    private readonly SharingGames games = new();
    public void Dispose() => games.Dispose();

    private void Zip(params (string Name, string Text)[] entries)
    {
        using var zip = ZipFile.Open(games.File, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            using var to = zip.CreateEntry(name).Open();
            to.Write(Encoding.UTF8.GetBytes(text));
        }
    }

    private const string Manifest = "format: 1\nname: Destiny 2\nparts: [pages]\n";
    private const string Game = "name: Destiny 2\n";

    [Fact]
    public void A_file_from_a_newer_format_is_refused_with_why()
    {
        Zip(("share.yaml", "format: 2\nname: Destiny 2\n"), ("game.yaml", Game));
        var work = games.Work;

        var refused = Assert.Throws<SharedGameException>(() => SharedGame.Open(games.File, work));

        Assert.Equal("This was shared from a newer Sidecar. Update to open it.", refused.Message);
        Assert.False(Directory.Exists(work));   // nothing left behind
    }

    [Fact]
    public void Parts_and_files_from_a_newer_Sidecar_are_left_out_and_said()
    {
        Zip(("share.yaml", "format: 1\nname: Destiny 2\nparts: [pages, journals]\nfuture: yes\n"), ("game.yaml", Game), ("journals/main.yaml", "x"));

        using var shared = SharedGame.Open(games.File, games.Work);

        Assert.Equal([SharePartKind.Pages], shared.Manifest.KnownParts);
        Assert.Equal(["Left out journals, from a newer Sidecar.", "Left out a file Sidecar doesn't bring in."], shared.LeftOut);
        Assert.False(File.Exists(Path.Combine(shared.Folder, "journals", "main.yaml")));
    }

    [Theory]
    [InlineData("../escape.md")]
    [InlineData("notes/../../escape.md")]
    [InlineData("C:/escape.md")]
    [InlineData("notes/con.md")]
    [InlineData("apps/run.exe")]
    [InlineData("playthroughs/main/progress.yaml")]
    public void A_file_outside_the_usual_places_is_never_unpacked(string name)
    {
        Zip(("share.yaml", Manifest), ("game.yaml", Game), (name, "x"));
        var work = games.Work;

        using var shared = SharedGame.Open(games.File, work);

        Assert.Equal(["game.yaml", "share.yaml"], Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order());
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(work)!, "escape.md")));
    }

    [Fact]
    public void Names_that_clash_when_case_is_ignored_refuse_the_file()
    {
        Zip(("share.yaml", Manifest), ("game.yaml", Game), ("notes/Raid.md", "a"), ("notes/RAID.md", "b"));

        Assert.Throws<SharedGameException>(() => SharedGame.Open(games.File, games.Work));
    }

    [Fact]
    public void A_file_that_isnt_a_zip_or_has_no_share_yaml_is_refused()
    {
        File.WriteAllText(games.File, "hello");
        Assert.Contains("isn't a zip", Assert.Throws<SharedGameException>(() => SharedGame.Open(games.File, games.Work)).Message);

        File.Delete(games.File);
        Zip(("game.yaml", Game));
        Assert.Contains("no share.yaml", Assert.Throws<SharedGameException>(() => SharedGame.Open(games.File, games.Work)).Message);
    }

    [Fact]
    public void A_file_holding_too_many_files_is_refused()
    {
        using (var zip = ZipFile.Open(games.File, ZipArchiveMode.Create))
            for (var n = 0; n <= SharedGame.MostEntries; n++) zip.CreateEntry($"notes/{n}.md");

        Assert.Contains("too many", Assert.Throws<SharedGameException>(() => SharedGame.Open(games.File, games.Work)).Message);
    }

    [Fact]
    public void Disposing_deletes_the_unpacked_folder()
    {
        Zip(("share.yaml", Manifest), ("game.yaml", Game));
        var shared = SharedGame.Open(games.File, games.Work);

        shared.Dispose();

        Assert.False(Directory.Exists(shared.Folder));
    }
}
