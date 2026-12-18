using System.Text.RegularExpressions;

namespace Sidecar.Core.Journals;

/// <summary>Someone named with an @ in the journal, and the entries that mention them, latest first.</summary>
public sealed partial record Person(string Name, IReadOnlyList<JournalEntry> Entries)
{
    /// <summary>Everyone mentioned, whoever came up latest first. Case doesn't matter; the latest way a name was written is shown.</summary>
    public static IReadOnlyList<Person> In(IReadOnlyList<JournalEntry> latestFirst) =>
        latestFirst.SelectMany(e => Mention().Matches(e.Happened + "\n" + e.Next).Select(m => (Name: m.Groups[1].Value, Entry: e)))
            .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Person(g.First().Name, g.Select(m => m.Entry).Distinct(ReferenceEqualityComparer.Instance).Cast<JournalEntry>().ToList())).ToList();

    // Not in the middle of something, such as an email address or a link's path.
    [GeneratedRegex(@"(?<![\w@/.:=-])@((?=\w*\p{L})[\p{L}\p{N}]\w*(?:['’-]\p{L}[\w]*)*)(?<!['’]s)")]
    private static partial Regex Mention();
}
