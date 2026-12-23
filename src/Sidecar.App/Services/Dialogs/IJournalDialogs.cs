namespace Sidecar.App.Services.Dialogs;

/// <summary>The form for a journal entry. An interface so view models don't touch windows.</summary>
public interface IJournalDialogs
{
    /// <summary>Asks for changes to a journal entry, saying why the last try failed, if it did.</summary>
    Task<(string Happened, string Next)?> EditJournal(string happened, string next, string? problem = null);
}
