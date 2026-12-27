using CommunityToolkit.Mvvm.Messaging;
using Sidecar.App.ViewModels;
using Sidecar.Core.Notes;
using Sidecar.App.ViewModels.Notes;
using Sidecar.Core.Config;

namespace Sidecar.App.Tests;

/// <summary>Messages from the editor page arrive late; one meant for an earlier load must not touch the open note.</summary>
public sealed class NotesViewModelTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-notes").FullName;
    private readonly string rescue = Path.Combine(Path.GetTempPath(), "sidecar-rescue-" + Guid.NewGuid().ToString("N"));
    private readonly NotesViewModel notes;
    private readonly StatusLine status = new();
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private int lastLoad;

    public NotesViewModelTests()
    {
        notes = new NotesViewModel(new NowPlaying(), status, new WeakReferenceMessenger(), new FakeDialogs(), new WindowsRecycleBin(), rescue);
        Directory.CreateDirectory(Path.Combine(folder, "notes"));
        foreach (var name in new[] { "alpha", "beta" }) File.WriteAllText(PathOf(name), name);
        notes.EditorLoadRequested += (_, _, load) => lastLoad = load;
        notes.Show(new ReadableGame("g", folder, new GameConfig { Name = "G" }, []));
    }

    private string PathOf(string name) => Path.Combine(folder, "notes", name + ".md");

    [Fact]
    public void Typing_in_the_open_note_saves_it()
    {
        notes.OnEditorChanged("alpha!", lastLoad);
        notes.Flush();
        Assert.Equal("alpha!", File.ReadAllText(PathOf("alpha")));
    }

    [Fact]
    public void A_late_message_from_the_previous_note_is_dropped()
    {
        var alphaLoad = lastLoad;
        notes.SelectedNote = notes.Notes[1];
        notes.OnEditorChanged("alpha!", alphaLoad);
        notes.Flush();
        Assert.Equal("beta", File.ReadAllText(PathOf("beta")));
    }

    [Fact]
    public void A_picture_pasted_into_the_open_note_is_saved_in_the_pictures_folder_beside_it()
    {
        var alphaLoad = lastLoad;
        Assert.Equal(Path.Combine(folder, "notes"), notes.TextFolder);
        var markdown = notes.PastePicture(Png, alphaLoad);
        Assert.StartsWith("![](pictures/", markdown);
        var saved = Assert.Single(Directory.GetFiles(Path.Combine(folder, "notes", "pictures")));
        Assert.Equal(Png, File.ReadAllBytes(saved));
        Assert.Equal($"![](pictures/{Path.GetFileName(saved)})", markdown);

        notes.SelectedNote = notes.Notes[1];
        Assert.Null(notes.PastePicture(Png, alphaLoad));
        Assert.Single(Directory.GetFiles(Path.Combine(folder, "notes", "pictures")));
    }

    [Fact]
    public void A_reloaded_page_gets_the_text_back_including_unsaved_edits()
    {
        notes.OnEditorChanged("alpha!", lastLoad);
        string? sent = null;
        notes.EditorLoadRequested += (text, _, _) => sent = text;
        notes.ResendToEditor();
        Assert.Equal("alpha!", sent);
    }

    [Fact]
    public void Typing_that_cannot_be_saved_is_kept_once_as_a_copy()
    {
        notes.OnEditorChanged("alpha!", lastLoad);
        using (File.Open(PathOf("alpha"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            notes.SelectedNote = notes.Notes[1];
            notes.Detach();
        }
        Assert.Equal("alpha", File.ReadAllText(PathOf("alpha")));
        Assert.Equal("alpha!", File.ReadAllText(PathOf("alpha (Sidecar copy)")));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(folder, "notes"), "*.md").Length);
        Assert.Contains("alpha (Sidecar copy)", status.Message);
    }

    [Fact]
    public void Typing_is_rescued_when_the_games_folder_is_gone()
    {
        notes.OnEditorChanged("alpha!", lastLoad);
        Directory.Delete(Path.Combine(folder, "notes"), true);
        notes.Detach();
        Assert.Equal("alpha!", File.ReadAllText(Assert.Single(Directory.GetFiles(rescue))));
        Assert.False(Directory.Exists(Path.Combine(folder, "notes")));
    }

    [Fact]
    public async Task Deleting_the_note_elsewhere_does_not_take_unsaved_typing_with_it()
    {
        notes.OnEditorChanged("alpha!", lastLoad);
        File.Delete(PathOf("alpha"));
        await notes.RefreshFromDisk();
        Assert.Equal("alpha!", File.ReadAllText(PathOf("alpha")));
    }

    public void Dispose()
    {
        notes.Dispose();
        Directory.Delete(folder, recursive: true);
        if (Directory.Exists(rescue)) Directory.Delete(rescue, recursive: true);
    }
}
