using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sidecar.App.Services;
using Sidecar.Core.Config;
using Sidecar.Core.Notes;

namespace Sidecar.App.ViewModels;

/// <summary>
/// The notes panel: the game's notes, the open note, autosave, and changes other programs make.
/// Edits save one second after typing stops, and whenever the note, the game or the window changes.
/// </summary>
public sealed partial class NotesViewModel : ObservableObject, IDisposable
{
    private readonly Action<string> report;
    private readonly IRecycleBin recycleBin;
    private readonly string rescueFolder;
    private readonly DispatcherTimer saveTimer;
    private readonly DispatcherTimer diskTimer;
    private FileSystemWatcher? watcher;
    private NoteSession? session;
    private bool resolvingConflict;
    private bool openingNewNote;   // a note just created is ready to type in
    private bool keepSession;   // set while re-selecting the note that's already open

    public NotesViewModel(Action<string> report, IRecycleBin? recycleBin = null, string? rescueFolder = null)
    {
        this.rescueFolder = rescueFolder ?? AppSettings.RescuedNotesFolder;
        this.report = report;
        this.recycleBin = recycleBin ?? new WindowsRecycleBin();
        Picker = new NotePickerViewModel(() => Notes, () => SelectedNote, note => SelectedNote = note);
        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Flush(); };
        // Coalesce bursts of file events (an editor's save is often several) into one check.
        diskTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        diskTimer.Tick += async (_, _) => { diskTimer.Stop(); await RefreshFromDisk(); };
    }

    public IDialogs? Dialogs { get; set; }

    /// <summary>Raised to put text in the editor, with a number the editor sends back with each change.</summary>
    public event Action<string, EditorLoad, int>? EditorLoadRequested;

    private int loadId;

    private void LoadEditor(string text, EditorLoad how) => EditorLoadRequested?.Invoke(text, how, ++loadId);

    /// <summary>Puts the open note, unsaved edits included, back in an editor page that started over.</summary>
    public void ResendToEditor() => LoadEditor(session?.EditorText ?? "", session is null ? EditorLoad.ReadOnly : EditorLoad.Open);

    public NotePickerViewModel Picker { get; }

    public ObservableCollection<NoteItem> Notes { get; } = [];

    [ObservableProperty] private GameEntry? game;
    [ObservableProperty] private NoteItem? selectedNote;

    public bool HasGame => Game?.Config is not null;
    public bool HasNotes => Notes.Count > 0;
    public bool ShowEmptyHint => HasGame && !HasNotes;

    public void Show(GameEntry? entry)
    {
        var sameGame = entry?.Config is not null && string.Equals(entry.FolderPath, Game?.FolderPath, StringComparison.OrdinalIgnoreCase);
        if (sameGame && session is not null && watcher is not null)
        {
            // The game was only re-read: leave the open note, its cursor and any unsaved typing alone.
            Game = entry;
            ReloadList(selectPath: SelectedNote?.Path);
            return;
        }
        var reopen = sameGame ? SelectedNote?.Path : null;
        FlushOrCopy();
        watcher?.Dispose();
        watcher = null;
        session = null;
        Game = entry;
        Notes.Clear();
        if (entry?.Config is not null)
        {
            foreach (var path in NoteFiles.List(entry.NotesPath)) Notes.Add(new NoteItem(path));
            Watch(entry.FolderPath);
        }
        NotifyListChanged();
        // Clear first: the new item can equal the old one (same path), and an equal value
        // wouldn't reopen the note.
        SelectedNote = null;
        SelectedNote = Notes.FirstOrDefault(n => string.Equals(n.Path, reopen, StringComparison.OrdinalIgnoreCase)) ?? Notes.FirstOrDefault();
    }

    partial void OnSelectedNoteChanged(NoteItem? oldValue, NoteItem? newValue)
    {
        if (keepSession) return;
        if (session is not null && oldValue is not null && session.Path == oldValue.Path) FlushOrCopy();
        session = null;
        if (newValue is null) { LoadEditor("", EditorLoad.ReadOnly); return; }
        try
        {
            session = NoteSession.Open(newValue.Path);
            LoadEditor(session.EditorText, openingNewNote ? EditorLoad.Focus : EditorLoad.Open);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            report($"Couldn't open {newValue.Title}: {e.Message}");
            LoadEditor("", EditorLoad.ReadOnly);
        }
    }

    /// <summary>
    /// Saves, then lets go of the open note and the folder watcher without clearing the panel,
    /// so the settings screens can rename or delete the game's folder. Show() picks up again.
    /// </summary>
    public void Detach()
    {
        FlushOrCopy();
        watcher?.Dispose();
        watcher = null;
        session = null;
    }

    /// <summary>
    /// The editor's text changed by typing. Messages take a moment to arrive, so one can belong to
    /// the note or the version that was open before; saving that would overwrite the wrong text.
    /// </summary>
    public void OnEditorChanged(string text, int fromLoad)
    {
        if (session is null || fromLoad != loadId) return;
        session.Edit(text);
        saveTimer.Stop();
        saveTimer.Start();
    }

    /// <summary>Saves any pending edit now; asks the user when the file changed outside Sidecar meanwhile.</summary>
    public void Flush()
    {
        if (TrySave() == SaveResult.Conflict && session is { } note) _ = ResolveConflict(note);
    }

    /// <summary>
    /// Saves before letting go of the note. When that fails, or there's a conflict and no time to
    /// ask, the editor's text is kept as a copy: beside the note, else in the rescue folder.
    /// </summary>
    private void FlushOrCopy()
    {
        var result = TrySave();
        if (result is not (SaveResult.Conflict or SaveResult.Failed) || session is null) return;
        if (copied is { } last && ReferenceEquals(last.Note, session) && last.Text == session.EditorText) return;
        var why = result == SaveResult.Conflict ? "the note changed outside Sidecar" : "the note couldn't be saved";
        var beside = Path.GetDirectoryName(session.Path)!;
        // A missing folder means the game was renamed or deleted; don't bring it back.
        foreach (var folder in new[] { beside, rescueFolder }.Where(f => f == rescueFolder || Directory.Exists(f)))
        {
            try
            {
                var copy = session.SaveCopy(folder);
                copied = (session, session.EditorText);
                report($"Saved your version as {(folder == beside ? NoteFiles.Title(copy) : copy)}; {why}.");
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { report($"Couldn't save a copy: {e.Message}"); }
        }
    }

    private (NoteSession Note, string Text)? copied;   // so one failure doesn't leave several copies

    private SaveResult TrySave()
    {
        saveTimer.Stop();
        if (session is null) return SaveResult.Unchanged;
        try { return session.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            report($"Couldn't save {NoteFiles.Title(session.Path)}: {e.Message}");
            return SaveResult.Failed;
        }
    }

    [RelayCommand]
    private async Task NewNote()
    {
        if (Game?.Config is null || Dialogs is null) return;
        var title = await Dialogs.AskText("New note", "Note title:");
        if (title is null) return;
        try
        {
            FlushOrCopy();
            var path = NoteFiles.Create(Game.NotesPath, title);
            openingNewNote = true;
            try { ReloadList(selectPath: path); }
            finally { openingNewNote = false; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { report($"Couldn't create the note: {e.Message}"); }
    }

    [RelayCommand]
    private async Task RenameNote()
    {
        if (SelectedNote is not { } note || Dialogs is null) return;
        var title = await Dialogs.AskText("Rename note", "New title:", note.Title);
        if (title is null || title == note.Title) return;
        try
        {
            FlushOrCopy();
            var newPath = NoteFiles.Rename(note.Path, title);
            session?.MovedTo(newPath);
            ReloadList(selectPath: newPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { report($"Couldn't rename the note: {e.Message}"); }
    }

    [RelayCommand]
    private async Task DeleteNote()
    {
        if (SelectedNote is not { } note || Dialogs is null) return;
        if (!await Dialogs.Confirm("Delete note", $"Move \"{note.Title}\" to the Recycle Bin?", "Delete")) return;
        try
        {
            FlushOrCopy();
            recycleBin.Delete(note.Path);
            session = null;   // only once the file is gone; a failed delete leaves the note open and saving
            ReloadList(selectPath: null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { report($"Couldn't delete the note: {e.Message}"); }
    }

    private void Watch(string gameFolder)
    {
        try
        {
            watcher = new FileSystemWatcher(gameFolder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            FileSystemEventHandler onChange = (_, _) => Dispatcher.UIThread.Post(() => { diskTimer.Stop(); diskTimer.Start(); });
            watcher.Changed += onChange;
            watcher.Created += onChange;
            watcher.Deleted += onChange;
            watcher.Renamed += (s, e) => onChange(s, e);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException)
        {
            report($"Won't notice notes changed outside Sidecar: {e.Message}");
        }
    }

    public async Task RefreshFromDisk()
    {
        if (Game is null || resolvingConflict) return;
        if (session is not null)
        {
            switch (session.CheckDisk())
            {
                case DiskChange.Reloaded:
                    LoadEditor(session.EditorText, EditorLoad.KeepPlace);
                    break;
                case DiskChange.Conflict:
                    await ResolveConflict(session);
                    break;
                case DiskChange.Deleted:
                    // Typing that was never saved puts the note back rather than vanishing with it.
                    if (session.HasUnsavedEdits) FlushOrCopy();
                    if (!File.Exists(session.Path)) session = null;
                    break;
            }
        }
        ReloadList(selectPath: SelectedNote?.Path);
    }

    private async Task ResolveConflict(NoteSession note)
    {
        if (Dialogs is null || resolvingConflict) return;
        resolvingConflict = true;
        try
        {
            saveTimer.Stop();
            var choice = await Dialogs.Choose("Note changed",
                $"\"{NoteFiles.Title(note.Path)}\" changed outside Sidecar while you had unsaved edits here. " +
                "Keeping yours moves the other version to the Recycle Bin.",
                "Keep my version", "Load the version on disk");
            if (!ReferenceEquals(note, session)) return;   // the note was closed while the dialog was up
            if (choice == 0) note.KeepMine(recycleBin);
            else if (choice == 1)
            {
                note.LoadDisk();
                LoadEditor(note.EditorText, EditorLoad.KeepPlace);
            }
            // Closed without choosing: nothing is written; the next edit asks again.
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { report(e.Message); }
        finally { resolvingConflict = false; }
    }

    /// <summary>Re-lists the notes, selecting the given path (or the first note) and keeping the open session when it's still selected.</summary>
    private void ReloadList(string? selectPath)
    {
        if (Game is null) return;
        var paths = NoteFiles.List(Game.NotesPath);
        var current = SelectedNote?.Path;
        if (paths.SequenceEqual(Notes.Select(n => n.Path)) && string.Equals(selectPath, current, StringComparison.OrdinalIgnoreCase) && (session is not null || current is null))
            return;

        Notes.Clear();
        foreach (var path in paths) Notes.Add(new NoteItem(path));
        NotifyListChanged();
        var target = Notes.FirstOrDefault(n => string.Equals(n.Path, selectPath, StringComparison.OrdinalIgnoreCase)) ?? Notes.FirstOrDefault();
        if (target is not null && session is not null && string.Equals(target.Path, session.Path, StringComparison.OrdinalIgnoreCase))
        {
            // Same note still open: swap the list item without reopening (and reloading) it.
            keepSession = true;
            try { SelectedNote = target; }
            finally { keepSession = false; }
        }
        else
        {
            SelectedNote = null;
            SelectedNote = target;
        }
    }

    private void NotifyListChanged()
    {
        Picker.ListChanged();
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(HasGame));
        OnPropertyChanged(nameof(ShowEmptyHint));
    }

    public void Dispose()
    {
        FlushOrCopy();
        watcher?.Dispose();
    }
}

/// <summary>How the editor takes a note: opened without taking focus, ready to type in, re-read at the same place, or locked.</summary>
public enum EditorLoad { Open, Focus, KeepPlace, ReadOnly }

public sealed record NoteItem(string Path)
{
    public string Title => NoteFiles.Title(Path);
}
