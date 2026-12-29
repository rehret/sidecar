using Sidecar.Core.Notes;
using Sidecar.Core.Sharing;

namespace Sidecar.Core.Tests.Sharing;

/// <summary>Two config folders, the sharer's and the friend's, and a way between them.</summary>
public sealed class SharingGames : IDisposable
{
    private readonly TempDir dir = new();

    public string Mine => dir.Combine("mine");
    public string Theirs => dir.Combine("theirs");
    public string File => dir.Combine("Destiny 2.sidecar");

    public string MyGame(string folder = "destiny-2") => Path.Combine(Mine, "games", folder);
    public string TheirGame(string folder = "destiny-2") => Path.Combine(Theirs, "games", folder);

    public string Work => dir.Combine("work-" + Guid.NewGuid().ToString("N"));

    /// <summary>Writes a file, making its folders.</summary>
    public static void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text.ReplaceLineEndings("\n"));
    }

    public static void Put(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, data);
    }

    /// <summary>Shares my game with everything it offers ticked.</summary>
    public void ShareAll(string folder = "destiny-2", IReadOnlyList<SharedExtension>? extensions = null)
    {
        var share = GameShare.Read(MyGame(folder), extensions ?? []);
        share.Write(File, share.Parts.SelectMany(p => p.Items).ToList());
    }

    /// <summary>Opens the file and brings in everything that isn't there already.</summary>
    public string OpenAll(string? into, Func<string, bool>? installed = null)
    {
        using var shared = SharedGame.Open(File, Work);
        var merge = new GameMerge(shared, Theirs, into, new Bin(), installed ?? (_ => false));
        return merge.Apply(merge.Parts.SelectMany(p => p.Items).Where(i => !i.IsAlreadyHere).ToList(), new DateOnly(2027, 1, 2));
    }

    public void Dispose() => dir.Dispose();

    public sealed class Bin : IRecycleBin
    {
        public void Delete(string path) => System.IO.File.Delete(path);
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }
}
