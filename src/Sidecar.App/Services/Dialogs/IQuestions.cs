namespace Sidecar.App.Services.Dialogs;

/// <summary>Plain questions: a line of text, a yes or no, one of a few choices, one of a long list. An interface so view models don't touch windows.</summary>
public interface IQuestions
{
    Task<string?> AskText(string title, string prompt, string initial = "");
    /// <summary>Like AskText, but an empty answer is an answer; null means it was cancelled.</summary>
    Task<string?> EditText(string title, string prompt, string initial, int lines = 8);
    Task<bool> Confirm(string title, string message, string confirmText);
    /// <summary>Returns the index of the chosen option, or -1 when the dialog is closed.</summary>
    Task<int> Choose(string title, string message, params string[] options);
    Task Inform(string title, string message);
    /// <summary>Has one picked from a list that can be long. Null when the dialog is closed.</summary>
    Task<int?> Pick(string title, string message, IReadOnlyList<string> options);
}
