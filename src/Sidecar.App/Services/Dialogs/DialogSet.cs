using Avalonia.Controls;

namespace Sidecar.App.Services.Dialogs;

/// <summary>Every kind of dialog for one window, carried from the window to the view model that hands them out.</summary>
public sealed record DialogSet(
    IQuestions Questions,
    IFilePickers FilePickers,
    IGoalDialogs GoalDialogs,
    IReferenceDialogs ReferenceDialogs,
    ISettingsDialogs SettingsDialogs,
    IJournalDialogs JournalDialogs)
{
    /// <summary>The dialogs that open over this window.</summary>
    public static DialogSet ForWindow(Window owner) => new(
        new Questions(owner),
        new FilePickers(owner),
        new GoalDialogs(owner),
        new ReferenceDialog(owner),
        new SettingsDialogs(owner),
        new JournalDialog(owner));
}
