using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Journals;

/// <summary>
/// Reads and changes playthroughs/&lt;folder&gt;/journal.yaml. Entries are found by their whole content in
/// the file as it is at that moment; one that changed elsewhere isn't touched.
/// </summary>
public sealed class JournalFile(string game, string playthrough)
{
    public const string FileName = "journal.yaml";

    public string Path => System.IO.Path.Combine(ListFiles.PlaythroughPath(game, playthrough), FileName);

    public Journal Load()
    {
        if (!File.Exists(Path)) return new Journal([], []);
        var problems = new List<string>();
        var root = ListFiles.Read(Path, problems, out var readable);
        var entries = new List<JournalEntry>();
        foreach (var (item, label) in ListFiles.Items(root, "entries", "Journal entry", problems))
        {
            var entry = new JournalEntry((ListFiles.Text(item, "date") ?? "").Trim(), JournalEntry.Clean(ListFiles.Text(item, "happened")), JournalEntry.Clean(ListFiles.Text(item, "next")));
            if (entry.Happened.Length + entry.Next.Length == 0) { problems.Add($"{label} says nothing."); continue; }
            if (entry.Date is null) problems.Add($"{label} needs a date like 2026-12-31.");
            entries.Add(entry);
        }
        var latestFirst = entries.Select((entry, at) => (entry, at)).OrderByDescending(e => e.entry.Date ?? DateOnly.MinValue).ThenByDescending(e => e.at);
        return new Journal(latestFirst.Select(e => e.entry).ToList(), problems, readable);
    }

    public void Add(JournalEntry entry)
    {
        RequireText(entry);
        Edit(p => p.Append(["entries"], Item(entry)));
    }

    public void Update(JournalEntry entry, JournalEntry changed)
    {
        RequireText(changed);
        Edit(p =>
        {
            var at = Find(p, entry);
            foreach (var (key, value) in Item(changed))
            {
                object[] path = ["entries", at, key];
                if (value is not null) p.Set(path, value);
                else if (p.Node(path) is not null)
                {
                    // On the line with the list dash it stays, as "".
                    try { p.Remove(path); }
                    catch (YamlPatchException) { p.Set(path, ""); }
                }
            }
        });
    }

    /// <summary>Takes an entry out, and says where it was.</summary>
    public int Remove(JournalEntry entry)
    {
        var at = -1;
        Edit(p => p.Remove(["entries", at = Find(p, entry)]));
        return at;
    }

    /// <summary>Puts a removed entry back where it was.</summary>
    public void Restore(JournalEntry entry, int at) => Edit(p =>
    {
        p.Append(["entries"], Item(entry));
        var last = Count(p) - 1;
        if (at >= 0 && at < last) p.Move(["entries"], last, at);
    });

    private void Edit(Action<YamlPatcher> edit)
    {
        // Writing into a folder that was renamed or deleted elsewhere would bring it back.
        if (!Directory.Exists(game)) throw new DirectoryNotFoundException("The game's folder no longer exists; nothing was changed.");
        if (Load() is { Readable: false } broken) throw new IOException($"{broken.Problems[0]} Fix that first; nothing was saved.");
        YamlFile.Edit(Path, edit);
    }

    private static void RequireText(JournalEntry entry)
    {
        if (entry.Happened.Length + entry.Next.Length == 0) throw new ArgumentException("Write something first.");
    }

    private static int Count(YamlPatcher p) => p.Node(["entries"]) is { Kind: YamlNodeKind.Sequence } list ? list.Items.Count : 0;

    private static int Find(YamlPatcher p, JournalEntry entry)
    {
        for (var i = Count(p) - 1; i >= 0; i--)
        {
            string Value(string key) => p.Node(["entries", i, key]) is { Kind: YamlNodeKind.Scalar } v ? v.Value ?? "" : "";
            if (new JournalEntry(Value("date").Trim(), JournalEntry.Clean(Value("happened")), JournalEntry.Clean(Value("next"))) == entry) return i;
        }
        throw new GameChangedException();
    }

    private static KeyValuePair<string, object?>[] Item(JournalEntry entry) =>
        [new("date", entry.DateText.Length > 0 ? entry.DateText : null), new("happened", entry.Happened.Length > 0 ? entry.Happened : null), new("next", entry.Next.Length > 0 ? entry.Next : null)];
}
