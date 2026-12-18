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

    [Fact]
    public void Sizes_that_would_hide_the_page_are_pulled_back()
    {
        new WindowLayout { Width = 1000, Height = 10, NotesWidth = 5000 }.Save(File);
        var layout = WindowLayout.Load(File);
        Assert.Equal(1000 - WindowLayout.SidebarWidth - WindowLayout.MinPageWidth, layout.NotesWidth);
        Assert.Equal(WindowLayout.MinHeight, layout.Height);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);
}
