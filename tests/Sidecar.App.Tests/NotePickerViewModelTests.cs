using Sidecar.App.ViewModels.Notes;

namespace Sidecar.App.Tests;

public class NotePickerViewModelTests
{
    private readonly List<NoteItem> notes = [.. new[] { "Boss order", "Bosses", "Map", "Optional bosses" }.Select(t => new NoteItem($@"C:\n\{t}.md"))];
    private NoteItem? opened;
    private readonly NotePickerViewModel picker;

    public NotePickerViewModelTests()
    {
        opened = notes[2];
        picker = new NotePickerViewModel(() => notes, () => opened, n => opened = n);
        picker.Reset();
    }

    private string[] Titles => [.. picker.Matches.Select(n => n.Title)];

    [Fact]
    public void Starts_with_every_note_and_the_open_one_highlighted()
    {
        Assert.Equal(4, picker.Matches.Count);
        Assert.Equal("Map", picker.Highlighted!.Title);
    }

    [Fact]
    public void Typing_matches_every_word_in_any_order_and_case()
    {
        picker.Filter = "BOSS";
        Assert.Equal(["Boss order", "Bosses", "Optional bosses"], Titles);
        picker.Filter = "boss opt";
        Assert.Equal(["Optional bosses"], Titles);
    }

    [Fact]
    public void Filtering_never_changes_the_open_note_until_one_is_opened()
    {
        picker.Filter = "boss";
        Assert.Equal("Map", opened!.Title);
        picker.MoveHighlight(1);
        picker.MoveHighlight(10);
        Assert.Equal("Optional bosses", picker.Highlighted!.Title);
        Assert.True(picker.OpenHighlighted());
        Assert.Equal("Optional bosses", opened!.Title);
    }

    [Fact]
    public void Opening_with_no_match_does_nothing()
    {
        picker.Filter = "zzz";
        Assert.True(picker.NoMatches);
        Assert.False(picker.OpenHighlighted());
        Assert.Equal("Map", opened!.Title);
    }

    [Fact]
    public void A_note_deleted_while_the_list_is_open_leaves_it_and_the_highlight_stays()
    {
        picker.Filter = "boss";
        picker.MoveHighlight(1);
        notes.RemoveAt(0);
        picker.ListChanged();
        Assert.Equal(["Bosses", "Optional bosses"], Titles);
        Assert.Equal("Bosses", picker.Highlighted!.Title);
    }
}
