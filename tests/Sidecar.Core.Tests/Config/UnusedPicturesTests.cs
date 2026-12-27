using Sidecar.Core.Config;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Tests.Config;

public class UnusedPicturesTests
{
    private sealed class FakeBin : IRecycleBin
    {
        public List<string> Deleted { get; } = [];
        public void Delete(string path) { if (path.Contains("locked")) throw new IOException("in use"); Deleted.Add(path); }
        public void DeleteFolder(string path) => Deleted.Add(path);
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    private static GameEntry Game(TempDir dir) => GameLibrary.LoadGame(dir.Combine("games", "g"));

    private static void Put(TempDir dir, string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(dir.Combine("games", "g", path))!); File.WriteAllText(dir.Combine("games", "g", path), text); }

    private static void Picture(TempDir dir, string path) { Directory.CreateDirectory(Path.GetDirectoryName(dir.Combine("games", "g", path))!); File.WriteAllBytes(dir.Combine("games", "g", path), Png); }

    [Fact]
    public void A_picture_no_note_text_card_or_list_names_is_unused_and_any_mention_keeps_one()
    {
        using var dir = new TempDir();
        Put(dir, "game.yaml", "name: G\n");
        Picture(dir, "notes/pictures/2026-12-26-1.png");                  // linked from a note
        Picture(dir, "notes/pictures/2026-12-26-2.png");                  // linked from a reference text, the long way round
        Picture(dir, "notes/pictures/old map (2).png");                   // linked with only its spaces escaped
        Picture(dir, "notes/pictures/café.png");                          // linked with everything escaped
        Picture(dir, "notes/pictures/2026-12-26-3.png");                  // nothing names it
        Picture(dir, "reference/pictures/Merchants.png");                 // a card's picture
        Picture(dir, "reference/pictures/Goal.webp");                     // named in a goal's notes in a list
        Picture(dir, "reference/pictures/2026-12-26-1.jpg");              // nothing names it
        Put(dir, "notes/pictures/desktop.ini", "not a picture");
        Put(dir, "notes/Route.md", "See ![](pictures/2026-12-26-1.png) and ![](pictures/old%20map%20(2).png) and ![](pictures/caf%C3%A9.png)\n");
        Put(dir, "reference/Tips.md", "![](../notes/pictures/2026-12-26-2.png)\n");
        Put(dir, "reference.yaml", "items:\n  - title: Merchants\n    url: https://x.y\n    picture: Merchants.png\n");
        Put(dir, "lists/goals.yaml", "entries:\n  - title: Boss\n    notes: looks like Goal.webp\n");

        var unused = Game(dir).FindUnusedPictures();

        Assert.Equal(["2026-12-26-1.jpg", "2026-12-26-3.png"], unused.Select(p => Path.GetFileName(p.Path)).Order(StringComparer.Ordinal));
        Assert.All(unused, p => Assert.Equal("G", p.Game));
        Assert.All(unused, p => Assert.Equal(Png.Length, p.Bytes));
    }

    [Fact]
    public void A_game_without_pictures_folders_has_none()
    {
        using var dir = new TempDir();
        Put(dir, "game.yaml", "name: G\n");
        Assert.Empty(Game(dir).FindUnusedPictures());
    }

    [Fact]
    public void Removing_tries_every_picture_and_then_says_which_stayed()
    {
        using var dir = new TempDir();
        var bin = new FakeBin();
        var pictures = new[] { new UnusedPicture("G", @"C:\a\locked.png", 1), new UnusedPicture("G", @"C:\a\free.png", 1) };
        var problem = Assert.Throws<IOException>(() => new GameEditor(dir.Path, bin).RemovePictures(pictures));
        Assert.Equal([@"C:\a\free.png"], bin.Deleted);
        Assert.Contains("locked.png", problem.Message);
    }
}
