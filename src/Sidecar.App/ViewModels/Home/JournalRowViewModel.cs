using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Journals;

namespace Sidecar.App.ViewModels.Home;

/// <summary>A journal entry on home.</summary>
public sealed partial class JournalRowViewModel(HomeViewModel home, JournalEntry entry, string day)
{
    public JournalEntry Entry => entry;
    public string Day => day;
    /// <summary>Everything that makes this row differ from another.</summary>
    public object Shows => (entry, day);
    public string Happened => entry.Happened;
    public string Next => entry.Next;
    public bool HasHappened => Happened.Length > 0;
    public bool HasNext => Next.Length > 0;
    public string NextLine => "Next: " + Next;

    [RelayCommand] private Task Edit() => home.Edit(entry);
    [RelayCommand] private void Delete() => home.Delete(entry);
}
