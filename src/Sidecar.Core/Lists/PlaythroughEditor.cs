using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;

namespace Sidecar.Core.Lists;

/// <summary>Adds, renames and deletes a game's playthroughs.</summary>
public sealed class PlaythroughEditor(string game, IRecycleBin? recycleBin = null)
{
    private readonly IRecycleBin recycleBin = recycleBin ?? new WindowsRecycleBin();

    /// <summary>
    /// Adds a playthrough and returns its folder. Shared lists are there already; copyOwn also brings over the own lists
    /// of the playthrough it's made from.
    /// </summary>
    public string Create(string name, string from, bool copyOwn)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A playthrough needs a name.");
        var source = new ProgressEditor(game, from);
        // Once there's a second one, the first has to exist as a folder to still be listed.
        if (!File.Exists(ListFiles.ProgressPath(game, from)))
        {
            var sourceName = source.Read().Name;
            source.Edit(file => file.SetName(sourceName));
        }

        var folder = Slug.Unique(name, candidate => Directory.Exists(ListFiles.PlaythroughPath(game, candidate)));
        new ProgressEditor(game, folder).Edit(file => file.SetName(name.Trim()));
        var ownLists = ListFiles.OwnLists(game, from);
        if (copyOwn && Directory.Exists(ownLists)) CopyOwnLists(ownLists, ListFiles.OwnLists(game, folder));
        return folder;
    }

    private static void CopyOwnLists(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*" + ListFiles.Extension))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }

    public void Rename(string folder, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A playthrough needs a name.");
        new ProgressEditor(game, folder).Edit(file => file.SetName(name.Trim()));
    }

    /// <summary>To the Recycle Bin. A game keeps at least one.</summary>
    public void Delete(string folder)
    {
        if (ListFiles.Playthroughs(game).Count < 2)
            throw new ArgumentException("A game keeps at least one playthrough.");
        recycleBin.DeleteFolder(ListFiles.PlaythroughPath(game, folder));
    }
}