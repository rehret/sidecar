using System.Text;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Notes;

/// <summary>Keeps the links in a game's notes right when what they lead to gets another name.</summary>
public sealed class NoteLinkEditor(string game, string playthrough, IRecycleBin recycleBin)
{
    private string Folder => Path.Combine(game, GameLibrary.NotesFolderName);

    private NoteTargets Targets() => NoteTargets.Of(NoteFiles.List(Folder), new ReferenceFiles(game, recycleBin).Load().Items, ListFiles.Lists(game, playthrough));

    /// <summary>Makes a change that gives a card or goal another name, then writes that name in the links to it.</summary>
    /// <param name="change">Returns the new name.</param>
    public LinkedRename Rename(NoteTarget target, Func<string> change)
    {
        NoteTarget? renamed = null;
        var done = GameFiles.Change(game, () =>
        {
            var before = Targets();
            renamed = Follow(target, before, change());
        }, NoteFiles.List(Folder));
        return new LinkedRename(done, target, renamed);
    }

    /// <summary>Gives it its old name back, also in links that were typed since.</summary>
    public void Undo(LinkedRename rename)
    {
        if (rename.Now is not { } now)
        {
            GameFiles.Undo(game, rename.Done);
            return;
        }
        Rename(now, () =>
        {
            // A note that was typed in since keeps that; only its links change.
            GameFiles.Undo(game, rename.Done.Where(c => !IsNote(c.Path) || File.Exists(c.Path) && File.ReadAllBytes(c.Path).SameAs(c.After)).ToList());
            return rename.Was.Name;
        });
    }

    private bool IsNote(string path) => string.Equals(Path.GetDirectoryName(path), Folder, StringComparison.OrdinalIgnoreCase);

    /// <summary>Renames a note, with the links to it. Returns its new path.</summary>
    public string RenameNote(string path, string title)
    {
        var moved = path;
        GameFiles.Change(game, () =>
        {
            var before = Targets();
            moved = NoteFiles.Rename(path, title);
            try { Follow(NoteTargets.Of(path), before, NoteFiles.Title(moved)); }
            catch
            {
                File.Move(moved, path);   // before its contents are put back
                throw;
            }
        }, NoteFiles.List(Folder));
        return moved;
    }

    /// <summary>Returns what the target is now.</summary>
    private NoteTarget? Follow(NoteTarget target, NoteTargets before, string name)
    {
        var after = Targets();
        // With another one of that name, it's the one that wasn't there.
        var renamed = after.All.Except(before.All).FirstOrDefault(t => t.Kind == target.Kind && Names.Same(t.Name, name)) ?? after.Get(target.Kind, name);
        foreach (var path in NoteFiles.List(Folder))
        {
            var (old, format) = TextFile.Read(path);
            var now = old;
            foreach (var link in NoteContents.Of(path, old).Links.Reverse())
            {
                if (before.Resolve(link.Text) is not { } match) continue;
                // One to something else keeps its text, unless that means the renamed one now.
                var wanted = match.Target == target ? renamed : match.Target;
                if (wanted is null || match.Target != target && after.Resolve(link.Text)?.Target == wanted) continue;
                now = now.Remove(link.At, match.NameLength).Insert(link.At, after.TextFor(wanted));
            }
            if (now == old) continue;
            if (Equals(format.Encoding, Encoding.Latin1) && now.Any(c => c > 0xFF)) format = format with { Encoding = new UTF8Encoding(false) };   // Latin-1 can't hold the new name
            TextFile.Write(path, now, format);
        }
        return renamed;
    }
}
