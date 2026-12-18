using Sidecar.App.ViewModels;
using Sidecar.Core.Config;

namespace Sidecar.App.Tests;

/// <summary>Messages from the editor page arrive late; one meant for an earlier load must not touch the open note.</summary>
public sealed class NotesViewModelTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-notes").FullName;
    private readonly NotesViewModel notes = new(_ => { });
    private int lastLoad;

    public NotesViewModelTests()
    {
        Directory.CreateDirectory(Path.Combine(folder, "notes"));
        foreach (var name in new[] { "alpha", "beta" }) File.WriteAllText(PathOf(name), name);
        notes.EditorLoadRequested += (_, _, load) => lastLoad = load;
        notes.Show(new GameEntry("g", folder, new GameConfig { Name = "G" }, []));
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
    public void A_reloaded_page_gets_the_text_back_including_unsaved_edits()
    {
        notes.OnEditorChanged("alpha!", lastLoad);
        string? sent = null;
        notes.EditorLoadRequested += (text, _, _) => sent = text;
        notes.ResendToEditor();
        Assert.Equal("alpha!", sent);
    }

    public void Dispose()
    {
        notes.Dispose();
        Directory.Delete(folder, recursive: true);
    }
}
