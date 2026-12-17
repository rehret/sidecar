using System.Text.Json;
using Sidecar.Core.Config;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Tests.Yaml;

/// <summary>
/// Runs every edit the settings screens make against every hand-commented file in Corpus/,
/// with \n and \r\n line endings. An add may rewrite one line (an empty "[]" value). Each edit is also applied to the parsed model; the patched
/// text must parse to the same model, keep every comment-only line, and lose few other lines.
/// </summary>
public class YamlPatcherCorpusTests
{
    private sealed record Edit(string Name, int MaxLinesLost, Func<GameConfig, bool> Applies, Action<YamlPatcher> Patch, Action<GameConfig> Model);

    private static readonly Edit[] Edits =
    [
        new("set name", 1, _ => true, p => p.Set(["name"], "Elden Ring: Nightreign"), m => m.Name = "Elden Ring: Nightreign"),
        new("set process", 1, _ => true, p => p.Set(["process"], "game.exe"), m => m.Process = "game.exe"),
        new("remove process", 1, _ => true, p => p.Remove(["process"]), m => m.Process = null),
        new("add page", 1, _ => true,
            p => p.Append(["pages"], [new("title", "New: Page"), new("url", "https://example.com/new?x=1#y")]),
            m => m.Pages.Add(new() { Title = "New: Page", Url = "https://example.com/new?x=1#y" })),
        new("edit first page url", 1, m => m.Pages.Count > 0, p => p.Set(["pages", 0, "url"], "https://changed.example/"), m => m.Pages[0].Url = "https://changed.example/"),
        new("edit last page title", 1, m => m.Pages.Count > 0, p => p.Set(["pages", PagesLast(p), "title"], "true"), m => m.Pages[^1].Title = "true"),
        new("remove first page", 3, m => m.Pages.Count > 0, p => p.Remove(["pages", 0]), m => m.Pages.RemoveAt(0)),
        new("remove last page", 3, m => m.Pages.Count > 0, p => p.Remove(["pages", PagesLast(p)]), m => m.Pages.RemoveAt(m.Pages.Count - 1)),
        new("move first page to last", 0, m => m.Pages.Count > 1, p => p.Move(["pages"], 0, PagesLast(p)), m => MoveItem(m.Pages, 0, m.Pages.Count - 1)),
        new("move last page to first", 0, m => m.Pages.Count > 1, p => p.Move(["pages"], PagesLast(p), 0), m => MoveItem(m.Pages, m.Pages.Count - 1, 0)),
        new("add app", 1, _ => true,
            p => p.Append(["apps"], [new("name", "New App"), new("path", @"C:\Program Files\New\new.exe"), new("args", new[] { "--a", "b c" }), new("autostart", true)]),
            m => m.Apps.Add(new() { Name = "New App", Path = @"C:\Program Files\New\new.exe", Args = ["--a", "b c"], Autostart = true })),
        new("toggle first app autostart", 1, m => m.Apps.Count > 0, p => p.Set(["apps", 0, "autostart"], !FirstAutostart(p)), m => m.Apps[0].Autostart = !m.Apps[0].Autostart),
        new("set first app path", 1, m => m.Apps.Count > 0, p => p.Set(["apps", 0, "path"], @"C:\Program Files\X\x.exe"), m => m.Apps[0].Path = @"C:\Program Files\X\x.exe"),
        new("set first app args", 3, m => m.Apps.Count > 0, p => p.Set(["apps", 0, "args"], new[] { "-x", "it's" }), m => m.Apps[0].Args = ["-x", "it's"]),
        new("remove first app args", 3, m => m.Apps.Count > 0, p => p.Remove(["apps", 0, "args"]), m => m.Apps[0].Args = []),
        new("remove first app", 6, m => m.Apps.Count > 0, p => p.Remove(["apps", 0]), m => m.Apps.RemoveAt(0)),
        new("move apps", 0, m => m.Apps.Count > 1, p => p.Move(["apps"], 1, 0), m => MoveItem(m.Apps, 1, 0)),
    ];

    public static TheoryData<string, string, bool> Cases()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var file in Directory.GetFiles(CorpusFolder, "*.yaml").Select(Path.GetFileName).Order())
            foreach (var edit in Edits)
                foreach (var crlf in new[] { false, true })
                    data.Add(file!, edit.Name, crlf);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Edit_keeps_comments_and_untouched_lines(string file, string editName, bool crlf)
    {
        var original = File.ReadAllText(Path.Combine(CorpusFolder, file)).Replace("\r\n", "\n");
        if (crlf) original = original.Replace("\n", "\r\n");
        var edit = Edits.Single(e => e.Name == editName);
        var expected = GameLibrary.Parse(original) ?? new GameConfig();
        if (!edit.Applies(expected)) return;

        var patcher = new YamlPatcher(original);
        edit.Patch(patcher);
        edit.Model(expected);
        var result = patcher.Text;

        var actual = GameLibrary.Parse(result) ?? new GameConfig();
        Assert.Equal(Json(expected), Json(actual));

        var before = Lines(original);
        var after = Lines(result);
        if (edit.Name.StartsWith("move"))
        {
            // A move reorders lines, so check that the same lines are all still there.
            Assert.Equal(before.Order(), after.Order());
        }
        else
        {
            var lost = LostLines(before, after);
            Assert.DoesNotContain(lost, l => l.TrimStart().StartsWith('#'));
            Assert.True(lost.Count <= edit.MaxLinesLost, $"Lost {lost.Count} lines:\n{string.Join("\n", lost)}\n---\n{result}");
        }

        if (crlf) Assert.DoesNotMatch(@"(?<!\r)\n", result);
        else Assert.DoesNotContain("\r", result);
    }

    private static string CorpusFolder => Path.Combine(AppContext.BaseDirectory, "Yaml", "Corpus");

    private static int PagesLast(YamlPatcher p) => (GameLibrary.Parse(p.Text)?.Pages.Count ?? 1) - 1;
    private static bool FirstAutostart(YamlPatcher p) => GameLibrary.Parse(p.Text)!.Apps[0].Autostart;

    private static void MoveItem<T>(List<T> list, int from, int to)
    {
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
    }

    private static string Json(GameConfig c) => JsonSerializer.Serialize(c);

    private static List<string> Lines(string text) => text.Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();

    /// <summary>Original lines that don't appear, in order, in the new text.</summary>
    private static List<string> LostLines(List<string> before, List<string> after)
    {
        var lost = new List<string>();
        var j = 0;
        foreach (var line in before)
        {
            var k = after.IndexOf(line, j);
            if (k < 0) lost.Add(line);
            else j = k + 1;
        }
        return lost;
    }
}
