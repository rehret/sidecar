using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Config;

namespace Sidecar.App.ViewModels.Home;

/// <summary>The two boxes a journal entry is written in. What's typed is kept as a draft until it's saved.</summary>
public sealed partial class JournalBoxViewModel(Action<JournalBoxViewModel> save, Action typed) : ObservableObject
{
    private bool loading;

    /// <summary>The day the typed text is about.</summary>
    public DateOnly? Day { get; set; }

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveCommand))] private string? happened = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveCommand))] private string? next = "";

    /// <summary>Null when nothing is typed.</summary>
    public Draft? Draft => new Draft(Happened ?? "", Next ?? "", Day) is { IsEmpty: false } draft ? draft : null;

    public void Load(Draft? draft)
    {
        loading = true;
        (Happened, Next) = (draft?.Happened ?? "", draft?.Next ?? "");
        Day = draft?.Day;
        loading = false;
    }

    partial void OnHappenedChanged(string? value) { if (!loading) typed(); }
    partial void OnNextChanged(string? value) { if (!loading) typed(); }

    private bool CanSave() => Draft is not null;

    [RelayCommand(CanExecute = nameof(CanSave))] private void Save() => save(this);
}
