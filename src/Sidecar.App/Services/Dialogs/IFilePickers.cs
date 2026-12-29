namespace Sidecar.App.Services.Dialogs;

/// <summary>The system's pickers for folders and files. An interface so view models don't touch windows.</summary>
public interface IFilePickers
{
    Task<string?> PickFolder(string title);
    Task<string?> PickPicture(string title, bool orProgram = false);
    /// <summary>Asks for pictures, tables or texts.</summary>
    Task<IReadOnlyList<string>> PickReferenceFiles(string title, bool several);
    /// <summary>Asks for a .sidecar file to open.</summary>
    Task<string?> PickSharedGame(string title);
    /// <summary>Asks where to save a .sidecar file.</summary>
    Task<string?> PickShareDestination(string title, string suggestedName);
}
