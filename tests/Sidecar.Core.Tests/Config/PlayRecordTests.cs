using Sidecar.Core.Config;

namespace Sidecar.Core.Tests.Config;

public sealed class PlayRecordTests
{
    private static DateTime At(int day, int hour) => new(2026, 12, day, hour, 0, 0);

    [Fact]
    public void Coming_back_later_keeps_the_session_before_in_view()
    {
        var monday = new PlayRecord().Active(At(14, 20), "Map", "https://m.example/a").Active(At(14, 22));
        Assert.Null(monday.Last(At(14, 23)));
        Assert.Equal("https://m.example/a", monday.Last(At(18, 19))!.PageUrl);

        var friday = monday.Active(At(18, 19));
        Assert.Equal(At(14, 20), friday.Last(At(18, 20))!.Start);
        Assert.Null(friday.Now(At(18, 20))!.PageUrl);
        Assert.Equal(At(18, 19), friday.Last(At(19, 9))!.Start);
    }

    [Fact]
    public void A_session_past_midnight_is_one_and_a_long_pause_ends_it()
    {
        var late = new PlayRecord().Active(At(14, 22)).Active(At(15, 1));
        Assert.Equal(new DateOnly(2026, 12, 14), late.Now(At(15, 2))!.Day);
        Assert.Null(late.Now(At(15, 5)));
        var back = late.Active(At(14, 23));   // the clock was set back
        Assert.Equal(At(15, 1), back.Current!.End);
        Assert.Null(back.Previous);
    }

    [Fact]
    public void Comes_back_from_the_file()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("sidecar-play").FullName, "window.json");
        var record = new PlayRecord().Active(At(14, 20), "Map", "https://m.example/a").Active(At(18, 20)) with { NowDraft = new("Got", "") };
        new WindowLayout { Sessions = new Dictionary<string, PlayRecord> { ["one/main"] = record } }.Save(path);
        Assert.Equal(record, WindowLayout.Load(path).Sessions!["one/main"]);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
