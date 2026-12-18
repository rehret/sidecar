using Sidecar.Core.Config;
using Sidecar.Core.Journals;

namespace Sidecar.Core.Tests.Journals;

public sealed class JournalTests : IDisposable
{
    private readonly TempDir dir = new();
    private readonly JournalFile file;

    public JournalTests()
    {
        Directory.CreateDirectory(dir.Path);
        file = new JournalFile(dir.Path, "main");
    }

    public void Dispose() => dir.Dispose();

    private static DateOnly Day(int day) => new(2026, 12, day);
    private void Write(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
        File.WriteAllText(file.Path, text.Replace("\r\n", "\n"));
    }
    private string[] Happened => file.Load().Entries.Select(e => e.Happened).ToArray();

    [Fact]
    public void Entries_are_written_as_designed_and_read_latest_first()
    {
        file.Add(new(Day(16), "Got the key.", "South side: try it"));
        file.Add(new(Day(18), "", "Only a plan"));
        file.Add(new(Day(16), "Later that day\r\nin two lines", ""));
        file.Add(new(Day(14), "Written late", ""));
        Assert.StartsWith("entries:\n  - date: 2026-12-16\n    happened: Got the key.\n    next: 'South side: try it'\n", File.ReadAllText(file.Path));
        Assert.Equal(["", "Later that day\nin two lines", "Got the key.", "Written late"], Happened);
        Assert.Empty(file.Load().Problems);
        Assert.Throws<ArgumentException>(() => file.Add(new(Day(18), " ", "\n")));
    }

    [Fact]
    public void Editing_and_deleting_touch_only_that_entry_and_can_be_put_back()
    {
        Write("# mine\nentries:\n  - date: 2026-12-10\n    happened: One   # keep\n  - date: 2026-12-10\n    happened: Two\n    next: Three\n  - date: 2026-12-11\n    happened: Last\n");
        var before = File.ReadAllText(file.Path);
        var two = file.Load().Entries.Single(e => e.Happened == "Two");
        var changed = new JournalEntry(Day(10), "Two!", "");
        file.Update(two, changed);
        Assert.Contains("happened: One   # keep", File.ReadAllText(file.Path));
        Assert.DoesNotContain("Three", File.ReadAllText(file.Path));
        file.Update(changed, two);
        Assert.Equal(before, File.ReadAllText(file.Path));

        var at = file.Remove(two);
        Assert.Equal(["Last", "One"], Happened);
        file.Restore(two, at);
        Assert.Equal(["Last", "Two", "One"], Happened);
        Assert.Throws<GameChangedException>(() => file.Update(changed, two));
        Assert.Throws<GameChangedException>(() => file.Remove(changed));
    }

    [Fact]
    public void Entries_without_a_date_are_reported_and_come_last()
    {
        Write("entries:\n  - date: yesterday\n    happened: Undated\n  - happened: None\n  - date: 2026-12-10\n  - date: 2026-12-11\n    happened: Fine\n");
        Assert.Equal(["Fine", "None", "Undated"], Happened);
        Assert.Equal(3, file.Load().Problems.Count);
        file.Remove(file.Load().Entries[2]);
        Assert.Equal(["Fine", "None"], Happened);
    }

    [Fact]
    public void A_file_that_cannot_be_read_is_never_written_to()
    {
        Write("entries: [oops\n");
        Assert.False(file.Load().Readable);
        Assert.Throws<IOException>(() => file.Add(new(Day(18), "New", "")));
        Assert.Equal("entries: [oops\n", File.ReadAllText(file.Path));
    }

    [Fact]
    public void A_field_beside_the_list_dash_can_be_emptied()
    {
        Write("entries:\n  - happened: One\n    next: Two\n    date: 2026-12-10\n");
        file.Update(file.Load().Entries[0], new(Day(10), "", "Two"));
        Assert.Equal(new JournalEntry(Day(10), "", "Two"), Assert.Single(file.Load().Entries));
    }

    [Fact]
    public void People_are_gathered_from_mentions_but_not_from_addresses()
    {
        file.Add(new(Day(10), "@mira joined. Write to me@mail.example or https://v.example/@channel", ""));
        file.Add(new(Day(12), "Met @Jean-Luc and @O'Neil, found @Mira's horse with @Mira.", "Ask @Ünal or @2B, not @42"));
        var people = Person.In(file.Load().Entries);
        Assert.Equal(["Jean-Luc", "O'Neil", "Mira", "Ünal", "2B"], people.Select(p => p.Name));
        Assert.Equal([Day(12), Day(10)], people[2].Entries.Select(e => e.Date!.Value));
    }
}
