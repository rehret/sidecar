using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Reference;

namespace Sidecar.Core.IO;

/// <summary>For changes that reach several of a game's files: all of them happen, or none, and they can be undone together.</summary>
public static class GameFiles
{
    /// <summary>Makes a change and returns what it did to which file. When it fails halfway, what was written is put back.</summary>
    /// <param name="also">Notes it can reach, which are left out otherwise.</param>
    public static IReadOnlyList<FileChange> Change(string game, Action change, IReadOnlyList<string>? also = null)
    {
        var before = Read(game, also);
        try { change(); }
        catch
        {
            foreach (var path in before.Keys.Union(Paths(game), StringComparer.OrdinalIgnoreCase).ToList())
                try { if (!(File.Exists(path) ? File.ReadAllBytes(path) : null).SameAs(before.GetValueOrDefault(path))) Put(path, before.GetValueOrDefault(path)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // the first failure is the one to report
            throw;
        }
        return Compare(before, Read(game, also));
    }

    /// <summary>Puts the files back, unless one has changed since.</summary>
    public static void Undo(string game, IReadOnlyList<FileChange> done)
    {
        if (!Directory.Exists(game) || done.Any(c => !(File.Exists(c.Path) ? File.ReadAllBytes(c.Path) : null).SameAs(c.After))) throw new GameChangedException();
        Change(game, () => { foreach (var change in done) Put(change.Path, change.Before); }, done.Select(c => c.Path).ToList());
    }

    private static List<FileChange> Compare(Dictionary<string, byte[]> before, Dictionary<string, byte[]> after) =>
        before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase).Select(p => new FileChange(p, before.GetValueOrDefault(p), after.GetValueOrDefault(p))).Where(c => !c.Before.SameAs(c.After)).ToList();

    /// <summary>The files Sidecar keeps its data in. Never notes, pictures or the files in reference/.</summary>
    private static List<string> Paths(string game)
    {
        var playthroughs = Path.Combine(game, ListFiles.PlaythroughsFolder);
        var folders = new[] { ListFiles.SharedLists(game) }
            .Concat(Directory.Exists(playthroughs) ? Directory.EnumerateDirectories(playthroughs).SelectMany(p => new[] { p, Path.Combine(p, ListFiles.ListsFolder) }) : []).Where(Directory.Exists);
        return new[] { GameLibrary.GameFileName, ReferenceFiles.IndexName, TermFile.Name }.Select(f => Path.Combine(game, f)).Where(File.Exists)
            .Concat(folders.SelectMany(f => Directory.EnumerateFiles(f, "*" + ListFiles.Extension)))
            .ToList();
    }

    private static Dictionary<string, byte[]> Read(string game, IReadOnlyList<string>? also) => Paths(game).Concat((also ?? []).Where(File.Exists)).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(p => p, File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);

    private static void Put(string path, byte[]? data)
    {
        if (data is not null) WholeFile.Write(path, data);
        else File.Delete(path);   // one that the change itself made
    }
}
