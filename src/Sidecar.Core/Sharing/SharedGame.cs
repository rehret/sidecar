using System.IO.Compression;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Sharing;

/// <summary>
/// A .sidecar file someone sent, checked and unpacked into a folder of its own, laid out like a game's folder.
/// Disposing deletes that folder.
/// </summary>
public sealed class SharedGame : IDisposable
{
    // Far above any game's setup, and far below what would fill a disk.
    public const long LargestFile = 256L * 1024 * 1024;
    public const long LargestUnpacked = 1024L * 1024 * 1024;
    public const int MostEntries = 5000;

    private SharedGame(string folder, ShareManifest manifest, IReadOnlyList<string> leftOut) => (Folder, Manifest, LeftOut) = (folder, manifest, leftOut);

    /// <summary>Where it was unpacked, laid out like a game's folder.</summary>
    public string Folder { get; }

    public ShareManifest Manifest { get; }

    /// <summary>What the file holds that this Sidecar doesn't bring in, in words.</summary>
    public IReadOnlyList<string> LeftOut { get; }

    public string Name => Manifest.Name.Length > 0 ? Manifest.Name : GameLibrary.LoadGame(Folder) is ReadableGame { Config.Name: { Length: > 0 } name } ? name : "Shared game";

    /// <summary>Checks the file and unpacks it. Throws <see cref="SharedGameException"/> when it can't be opened.</summary>
    /// <param name="workFolder">A folder to unpack into, which this creates; it's deleted again on Dispose, or here when the file is refused.</param>
    public static SharedGame Open(string file, string workFolder)
    {
        if (!File.Exists(file)) throw new SharedGameException("That file isn't there anymore.");
        if (new FileInfo(file).Length > LargestFile) throw new SharedGameException("That file is too big to be a shared game.");
        Directory.CreateDirectory(workFolder);
        try
        {
            var leftOutFiles = Unpack(file, workFolder);
            var manifestPath = Path.Combine(workFolder, ShareManifest.FileName);
            if (!File.Exists(manifestPath)) throw new SharedGameException("This file isn't a shared game: it has no share.yaml.");
            var manifest = ShareManifest.Parse(TextFile.Read(manifestPath).Text);
            if (!File.Exists(Path.Combine(workFolder, GameLibrary.GameFileName))) throw new SharedGameException("This shared game has no game.yaml.");
            var leftOut = manifest.UnknownParts.Select(p => $"Left out {p}, from a newer Sidecar.").ToList();
            if (leftOutFiles > 0) leftOut.Add(leftOutFiles == 1 ? "Left out a file Sidecar doesn't bring in." : $"Left out {leftOutFiles} files Sidecar doesn't bring in.");
            return new SharedGame(workFolder, manifest, leftOut);
        }
        catch
        {
            TryDelete(workFolder);
            throw;
        }
    }

    /// <summary>Unpacks the files in their usual places. Returns how many others were skipped.</summary>
    private static int Unpack(string file, string workFolder)
    {
        ZipArchive zip;
        try { zip = ZipFile.OpenRead(file); }
        catch (InvalidDataException) { throw new SharedGameException("This file isn't a shared game: it isn't a zip Sidecar can read."); }
        using (zip)
        {
            if (zip.Entries.Count > MostEntries) throw new SharedGameException("This file holds too many files to be a shared game.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var skipped = 0;
            long unpacked = 0;
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith('/')) continue;   // a folder
                if (PlaceOf(name) is not { } place) { skipped++; continue; }
                if (!seen.Add(name)) throw new SharedGameException($"This file holds {name} twice.");
                var path = Path.Combine(workFolder, Path.Combine(place));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var to = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                try
                {
                    using var from = entry.Open();
                    unpacked += CopyAtMost(from, to, LargestUnpacked - unpacked);
                }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException)
                {
                    throw new SharedGameException($"This file is damaged: {name} in it can't be read.");
                }
            }
            return skipped;
        }
    }

    /// <summary>Copies, counting what really comes out rather than what the zip says will.</summary>
    private static long CopyAtMost(Stream from, Stream to, long left)
    {
        var buffer = new byte[81920];
        long copied = 0;
        int read;
        while ((read = from.Read(buffer)) > 0)
        {
            copied += read;
            if (copied > left) throw new SharedGameException("This file unpacks to too much to be a shared game.");
            to.Write(buffer, 0, read);
        }
        return copied;
    }

    private static readonly string[] TopFiles = [ShareManifest.FileName, GameLibrary.GameFileName, TermFile.Name, ReferenceFiles.IndexName];

    /// <summary>Where a file in the zip goes, as folder names and a file name; null when it isn't a part Sidecar brings in.</summary>
    internal static string[]? PlaceOf(string name)
    {
        var parts = name.Split('/');
        if (parts.Any(p => !FileNames.IsSafe(p))) return null;
        return parts switch
        {
            [var top] when TopFiles.Contains(top, StringComparer.OrdinalIgnoreCase) || GamePicture.IsPictureFile(top) => parts,
            [ListFiles.ListsFolder, var list] when HasExtension(list, ListFiles.Extension) => parts,
            [ReferenceFiles.FolderName, var item] when !Same(item, PastedPictures.FolderName) => parts,
            [GameLibrary.NotesFolderName, var note] when HasExtension(note, Notes.NoteFiles.Extension) => parts,
            [ReferenceFiles.FolderName or GameLibrary.NotesFolderName, PastedPictures.FolderName, _] => parts,
            _ => null,
        };
    }

    private static bool HasExtension(string name, string extension) => Same(Path.GetExtension(name), extension);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string folder)
    {
        try { Directory.Delete(folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // left in the temporary folder
    }

    public void Dispose() => TryDelete(Folder);
}
