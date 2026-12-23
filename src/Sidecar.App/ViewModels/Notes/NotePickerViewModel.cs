using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Sidecar.App.ViewModels.Notes;

/// <summary>
/// The searchable list behind the note title. Typing narrows it; the highlighted note is only a
/// candidate until it's opened, so filtering never closes the note being edited.
/// </summary>
public sealed partial class NotePickerViewModel(Func<IEnumerable<NoteItem>> notes, Func<NoteItem?> current, Action<NoteItem> open) : ObservableObject
{
    public ObservableCollection<NoteItem> Matches { get; } = [];

    [ObservableProperty] private string filter = "";
    [ObservableProperty] private NoteItem? highlighted;

    public bool NoMatches => Matches.Count == 0;

    /// <summary>Starts over with every note listed and the open one highlighted.</summary>
    public void Reset()
    {
        Filter = "";
        Refresh();
    }

    /// <summary>The notes changed, perhaps with the list open: show the new ones, keeping the highlight if it's still there.</summary>
    public void ListChanged()
    {
        var was = Highlighted;
        Refresh();
        if (was is not null && Matches.Contains(was)) Highlighted = was;
    }

    partial void OnFilterChanged(string value) => Refresh();

    /// <summary>A note matches when its title contains every word typed, in any order.</summary>
    private void Refresh()
    {
        var words = (Filter ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Matches.Clear();
        foreach (var note in notes().Where(n => words.All(w => n.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)))) Matches.Add(note);
        Highlighted = words.Length == 0 && current() is { } open && Matches.Contains(open) ? open : Matches.FirstOrDefault();
        OnPropertyChanged(nameof(NoMatches));
    }

    public void MoveHighlight(int by)
    {
        if (Matches.Count == 0) return;
        var i = Highlighted is null ? -1 : Matches.IndexOf(Highlighted);
        Highlighted = Matches[Math.Clamp(i + by, 0, Matches.Count - 1)];
    }

    /// <summary>Opens the highlighted note; false when nothing matches.</summary>
    public bool OpenHighlighted()
    {
        if (Highlighted is not { } note) return false;
        open(note);
        return true;
    }
}
