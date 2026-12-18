using Sidecar.Core.Config;

namespace Sidecar.Core.Tests.Config;

public sealed class WindowLayoutTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-layout").FullName;
    private string File => Path.Combine(folder, "new", "window.json");

    [Fact]
    public void Comes_back_as_it_was_saved()
    {
        var layout = new WindowLayout { Width = 1200, Height = 700, Maximized = true, SidebarOpen = false, NotesOpen = false, NotesWidth = 500 };
        layout.Save(File);
        Assert.Equal(layout, WindowLayout.Load(File));
    }

    [Fact]
    public void A_missing_or_broken_file_means_the_defaults()
    {
        Assert.Equal(new WindowLayout(), WindowLayout.Load(File));
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, "{ not json");
        Assert.Equal(new WindowLayout(), WindowLayout.Load(File));
    }

    [Theory]
    [InlineData("""{"Width":1e999,"Height":1e999,"NotesWidth":1e999}""", WindowLayout.MaxSize)]
    [InlineData("""{"Width":-5,"Height":0,"NotesWidth":1}""", WindowLayout.MinWidth)]
    public void Impossible_sizes_are_pulled_back(string json, double width)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, json);
        Assert.Equal(width, WindowLayout.Load(File).Width);
    }

    [Theory]
    [InlineData(420, 1500, true, 420)]
    [InlineData(420, 900, true, 343)]     // 232 sidebar + 320 page + 5 splitter leaves 343
    [InlineData(420, 860, true, 303)]
    [InlineData(1100, 1500, false, 1100)] // no sidebar, more room
    [InlineData(1100, 1500, true, 943)]
    [InlineData(420, 100, true, 280)]
    public void Notes_shrink_to_fit_the_window(double wanted, double window, bool sidebar, double drawn)
    {
        var layout = new WindowLayout { NotesWidth = wanted, SidebarOpen = sidebar };
        Assert.Equal(drawn, layout.NotesWidthIn(window));
        Assert.Equal(wanted, layout.NotesWidth);
    }

    [Fact]
    public void A_wide_notes_panel_is_remembered_whatever_the_window_was()
    {
        new WindowLayout { NotesWidth = 1196, Maximized = true }.Save(File);
        Assert.Equal(1196, WindowLayout.Load(File).NotesWidth);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);
}
