using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Tests.Reference;

/// <summary>What changes to goals must leave alone: other goals' places, comments, and every file when one can't be written.</summary>
public sealed class GoalSafetyTests : IDisposable
{
    private sealed class Bin : IRecycleBin
    {
        public void Delete(string path) => File.Delete(path);
        public void DeleteFolder(string path) => Directory.Delete(path, true);
    }

    private static readonly DateOnly Day1 = new(2026, 12, 19);
    private readonly TempDir dir = new();
    private string Game => dir.Combine("games", "one");
    private ListEditor Editor => new(Game, "main", new Bin(), Day1);
    private ProgressEditor Progress => new(Game, "main", Day1);
    private CardEditor Cards => new(Game, "main", new Bin(), Day1);
    private ReferenceFiles Files => new(Game, new Bin());
    private Playthrough Playthrough => new(ListFiles.Lists(Game, "main"), ListFiles.LoadProgress(Game, "main"), Files.Load().Items);
    private IReadOnlyList<Goal> Goals => Playthrough.Lists.Single(l => l.Definition.File == "a").Goals;
    private GoalListDefinition List => ListFiles.Lists(Game, "main").Single(l => l.File == "a");
    private string Places => string.Join(" ", Goals.Select(goal => $"{goal.Definition.Title}:{goal.Place}"));

    public GoalSafetyTests() => Write("game.yaml", "name: One\n");
    public void Dispose() => dir.Dispose();

    private string PathOf(string file) => Path.Combine([Game, .. file.Split('/')]);
    private string Read(string file) => File.ReadAllText(PathOf(file));

    private void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(file))!);
        File.WriteAllText(PathOf(file), text.Replace("\r\n", "\n"));
    }

    [Fact]
    public void Including_another_goal_starts_only_that_one()
    {
        Write("lists/a.yaml", "entries:\n  - title: Big\n    includes: [One]\n  - title: One\n  - title: Two\n    includes: [Three]\n  - title: Three\n");
        Cards.Start("a", "Big");
        Progress.PutInLater(List, "One");
        Cards.Include(new GoalOrCard(null, List, "Big"), new GoalOrCard(null, List, "Two"));
        Assert.Equal("Big:Working One:Later Two:Working Three:Working", Places);
    }

    [Fact]
    public void A_goal_made_of_entries_in_later_is_in_later_too()
    {
        Write("lists/a.yaml", "entries:\n  - title: One\n  - title: Two\n  - title: Three\n");
        Progress.PutInLater(List, "One");
        Progress.PutInLater(List, "Two");
        Editor.Group(List, ["One", "Two"], "Goal");
        Assert.Equal("Goal:Later Three:Working", Places);
        Editor.Group(List, ["Three"], "Goal");   // one that's worked on brings it back
        Assert.Equal("Goal:Working", Places);
    }

    [Fact]
    public void Grouping_entries_in_later_under_a_goal_finished_before_keeps_it_finished()
    {
        Write("lists/a.yaml", "entries:\n  - title: One\n  - title: Two\n");
        Write("playthroughs/main/progress.yaml", "entries:\n  - list: a\n    title: Goal\n    place: finished\n  - list: a\n    title: One\n    place: later\n");
        Editor.Group(List, ["One"], "Goal");
        Assert.Equal("Goal:Finished Two:Working", Places);
    }

    [Fact]
    public void A_goal_is_ready_once_what_it_includes_is_finished()
    {
        Write("lists/a.yaml", "entries:\n  - title: Big\n    includes: [Small]\n    needs: [Aim]\n  - title: Small\n    needs: [Core]\n  - title: Pair\n    includes: [Small]\n  - title: Plain\n");
        Write("playthroughs/main/progress.yaml", "have: [Aim, Core]\n");
        (bool Ready, bool CanFinish) Of(string title) => Goals.Single(goal => goal.Definition.Title == title) is var goal ? (goal.IsReady(), goal.CanFinish()) : default;
        Assert.Equal((false, false), Of("Big"));
        Assert.Equal((false, false), Of("Pair"));
        Assert.Equal((false, true), Of("Plain"));
        Assert.Equal("Small", Goals[0].FindBlockingGoals().Single().Definition.Title);
        Progress.SetState(List, "Small", true);
        Assert.Equal((true, true), Of("Big"));
        Assert.Equal((true, true), Of("Pair"));
        Progress.SetState(List, "Small", false);
        Cards.Start("a", "Big");
        Progress.PutInLater(List, "Small");
        Assert.Equal((true, true), Of("Big"));   // put off on purpose
    }

    [Fact]
    public void A_link_moves_to_another_goal_here_or_in_another_list()
    {
        Write("lists/a.yaml", "entries:\n  - title: One\n    links:\n      # the good one\n      - title: Build\n        url: https://x.example/1\n      - https://x.example/2\n  - title: Two\n");
        Write("lists/b.yaml", "entries:\n  - title: Far\n");
        var link = List.Goals[0].Links[0];
        Editor.MoveLinkTo(List, "One", null, link, List, "Two");
        Assert.Equal("entries:\n  - title: One\n    links:\n      - https://x.example/2\n  - title: Two\n    links:\n      # the good one\n      - title: Build\n        url: https://x.example/1\n", Read("lists/a.yaml"));
        GoalListDefinition Other() => ListFiles.Lists(Game, "main").Single(l => l.File == "b");
        Editor.MoveLinkTo(List, "Two", null, link, Other(), "Far");
        Assert.Empty(List.Goals[1].Links);
        Assert.Equal(link, Other().Goals.Single().Links.Single());
        Editor.AddLink(List, "One", null, link);
        Editor.MoveLinkTo(List, "One", null, link, Other(), "Far");   // it's there already
        Assert.Equal((1, 1), (List.Goals[0].Links.Count, Other().Goals.Single().Links.Count));
    }

    [Fact]
    public void A_link_moves_to_another_list_as_it_was_written()
    {
        Write("lists/a.yaml", "entries:\n  - title: One\n    links:\n      # the good one\n      - title: Build   # v2\n        url: https://x.example/1\n        rating: 5\n      - https://x.example/2\n");
        Write("lists/b.yaml", "entries:\n- title: Far\n");
        var (link, to) = (List.Goals[0].Links[0], ListFiles.Lists(Game, "main").Single(l => l.File == "b"));
        Editor.MoveLinkTo(List, "One", null, link, to, "Far");
        Assert.Equal("entries:\n  - title: One\n    links:\n      - https://x.example/2\n", Read("lists/a.yaml"));
        var moved = Read("lists/b.yaml");
        Assert.Equal("entries:\n- title: Far\n  links:\n    # the good one\n    - title: Build   # v2\n      url: https://x.example/1\n      rating: 5\n", moved);
        Assert.Throws<GameChangedException>(() => Editor.MoveLinkTo(List, "One", null, new ListLink(null, "https://x.example/gone"), to, "Far"));
        Assert.Equal(moved, Read("lists/b.yaml"));
    }

    [Fact]
    public void Goals_that_include_each_other_do_not_wait_forever()
    {
        Write("lists/a.yaml", "entries:\n  - title: One\n    includes: [Two]\n  - title: Two\n    includes: [One]\n  - title: Three\n    includes: [One]\n");
        Assert.Equal([true, true, false], Goals.Select(goal => goal.CanFinish()));
    }

    [Fact]
    public void A_moved_need_is_written_as_it_was()
    {
        Write("lists/a.yaml", "entries:\n  - title: One\n    needs:\n      # from the vendor\n      - name: Aim\n        source: Fortuna   # rotation C\n        about: |\n          two\n            lines\n      - Key\n  - title: Two\n  - title: Three\n    needs:\n    - Rank\n");
        Editor.MoveNeedTo(List, "One", "Aim", "Two");
        Assert.Equal("entries:\n  - title: One\n    needs:\n      - Key\n  - title: Two\n    needs:\n      # from the vendor\n      - name: Aim\n        source: Fortuna   # rotation C\n        about: |\n          two\n            lines\n  - title: Three\n    needs:\n    - Rank\n", Read("lists/a.yaml"));
        Editor.MoveNeedTo(List, "Two", "Aim", "Three");   // into a list that's written further left
        Assert.EndsWith("    needs:\n    - Rank\n    # from the vendor\n    - name: Aim\n      source: Fortuna   # rotation C\n      about: |\n        two\n          lines\n", Read("lists/a.yaml"));
        Assert.Equal(["Key"], List.Goals[0].Needs.Select(n => n.Name));
    }

    [Fact]
    public void A_change_to_a_need_happens_whole_or_not_at_all()
    {
        Write("lists/a.yaml", "entries:\n  - title: One\n    needs:\n      - Aim\n      - name: Own\n        part: true\n  - title: Two\n");
        Write("playthroughs/main/progress.yaml", "have:\n  - Aim\n  - name: Own\n    list: a\n    goal: One\nentries:\n  - list: a\n    title: One\n    place: working\n");
        var before = Read("lists/a.yaml");
        using (new FileStream(PathOf("playthroughs/main/progress.yaml"), FileMode.Open, FileAccess.Read, FileShare.Read))   // another program has it open
            foreach (var change in new Action[]
            {
                () => Editor.SetPart(List, "One", "Aim", true), () => Editor.RemoveNeed(List, "One", "Own"), () => Editor.MoveNeedTo(List, "One", "Own", "Two"),
                () => Editor.RenameNeedHere(List, "One", "Own", "Mine"), () => Editor.RenameNeed("Aim", "Steady"), () => Editor.RenameGoal(List, "One", "First"), () => Editor.RemoveGoal(List, "One"),
            })
            {
                Assert.ThrowsAny<Exception>(change);
                Assert.Equal(before, Read("lists/a.yaml"));
            }
    }

    [Fact]
    public async Task Pinning_is_refused_while_a_list_has_a_mistake_in_it()
    {
        Write("lists/a.yaml", "entries:\n  - title: [oops\n");
        Write("reference.yaml", "items:\n  - title: A\n    url: https://x.example/a\n");
        var pin = Task.Run(() => Cards.Pin(Files.Load().Items.Single()));
        var error = await Assert.ThrowsAsync<IOException>(() => pin.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("Fix that first", error.Message);
    }

    [Theory]
    [InlineData("Dante & Noctua")]
    [InlineData("AC/DC #1 = 2")]
    public void Any_name_can_be_looked_up(string name)
    {
        var looks = new LookUps([new LookupConfig { Name = "Wiki", Url = "https://wiki.example/?search={name}" }], []);
        Assert.Equal(name, looks.Open(looks.Choose(name, [], []).Single()).For);
        Assert.Null(looks.NameIn("https://wiki.example/?search=Aim&page=2"));
    }
}
