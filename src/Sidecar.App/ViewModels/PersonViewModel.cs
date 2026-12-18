using CommunityToolkit.Mvvm.Input;

namespace Sidecar.App.ViewModels;

/// <summary>Someone named with an @ in the journal.</summary>
public sealed partial class PersonViewModel(HomeViewModel home, string name, bool isShown, IReadOnlyList<JournalRowViewModel> entries)
{
    public string Name => name;
    public bool IsShown => isShown;
    public IReadOnlyList<JournalRowViewModel> Entries => entries;
    [RelayCommand] private void Toggle() => home.ShowPerson(isShown ? null : name);
}
