using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels;

/// <summary>Adds needs, one after another, to an entry. Used in the panel and on a list's own screen.</summary>
public sealed partial class NeedFormViewModel : ObservableObject
{
    private readonly ListsViewModel owner;
    private readonly Action close;

    public NeedFormViewModel(ListsViewModel owner, IReadOnlyList<EntryChoice> entries, EntryChoice? selected, Action close)
    {
        this.owner = owner;
        this.close = close;
        this.entries = entries;
        this.selected = selected ?? entries.FirstOrDefault();
        knownNames = owner.NeedNames();
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowEntries))] private IReadOnlyList<EntryChoice> entries;
    public bool ShowEntries => Entries.Count > 1;
    [ObservableProperty] private EntryChoice? selected;
    [ObservableProperty] private IReadOnlyList<string> knownNames;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(KnownKind), nameof(AsksKind))] private string? name = "";
    [ObservableProperty] private string? amount = "";
    [ObservableProperty] private bool usedUp;
    /// <summary>Belongs to this goal alone.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(KnownKind), nameof(AsksKind))] private bool part;
    [ObservableProperty] private bool nice;
    [ObservableProperty] private string? error;

    private bool? Known => Part || string.IsNullOrWhiteSpace(Name) ? null : owner.Everywhere.Requirements.IsConsumed(Name);
    public bool AsksKind => Known is null;
    public string? KnownKind => Known switch { true => "Already in this game, as something that gets used up.", false => "Already in this game, as something you keep.", null => null };

    /// <summary>
    /// Takes the entries as they are now. When the one that was picked is gone or renamed, nothing is
    /// picked, rather than another one quietly, unless there's only one left.
    /// </summary>
    public void Offer(IReadOnlyList<EntryChoice> now)
    {
        if (now.SequenceEqual(Entries)) return;
        var picked = Selected;
        Entries = now;
        Selected = null;
        Selected = now.FirstOrDefault(e => e.Id == picked?.Id) ?? (now.Count == 1 ? now[0] : null);
    }

    /// <summary>Raised after a need was added, so the view can put the cursor back on the name.</summary>
    public event Action? Added;

    [RelayCommand]
    private void Add()
    {
        Error = null;
        if (string.IsNullOrWhiteSpace(Name)) return;
        if (Selected is not { } entry) { Error = "Pick the entry that needs it."; return; }
        int? count = null;
        if (!string.IsNullOrWhiteSpace(Amount))
        {
            if (!int.TryParse(Amount, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var typed) || typed < 1)
            {
                Error = "The amount has to be a whole number, 1 or more.";
                return;
            }
            count = typed;
        }
        if (owner.AddNeed(entry, Name, count, UsedUp, Part, Nice) is { } problem) { Error = problem; return; }
        Name = Amount = "";
        KnownNames = owner.NeedNames();
        Added?.Invoke();
    }

    [RelayCommand] private void Close() => close();
}
