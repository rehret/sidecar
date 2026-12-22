using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Notes;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Lists;

/// <summary>
/// Every change to a game's lists, progress and playthroughs. Items are found by name in the file
/// as it is at that moment, so an edit made elsewhere is never written over at a stale position.
/// Changes that touch a list and its progress happen whole or not at all.
/// </summary>
/// <param name="today">The day to write on what changes; the computer's own when not given.</param>
public sealed class ListEditor(string game, string playthrough, IRecycleBin? recycleBin = null, DateOnly? today = null)
{
    private DateOnly Today => today ?? DateOnly.FromDateTime(DateTime.Now);

    private readonly IRecycleBin recycleBin = recycleBin ?? new WindowsRecycleBin();

    // ---- lists ----

    /// <summary>Creates a list and returns its file name. Never one that old progress still refers to.</summary>
    public string CreateList(string name, bool shared)
    {
        Require(name, "A list needs a name.");
        RequireGame();
        var file = Slug.Unique(name, Taken);
        YamlFile.Edit(System.IO.Path.Combine(shared ? ListFiles.SharedLists(game) : ListFiles.OwnLists(game, playthrough), file + ListFiles.Extension), p => p.Set(["name"], name.Trim()));
        return file;
    }

    private bool Taken(string file) =>
        File.Exists(System.IO.Path.Combine(ListFiles.SharedLists(game), file + ListFiles.Extension))
        || ListFiles.Playthroughs(game).Any(p => File.Exists(System.IO.Path.Combine(ListFiles.OwnLists(game, p.Folder), file + ListFiles.Extension))
            || RefersTo(p.Folder, file));

    private bool RefersTo(string user, string file)
    {
        var progress = ListFiles.LoadProgress(game, user);
        // What can't be read may still mention it.
        return progress.Readable ? progress.Entries.Any(e => string.Equals(e.List, file, StringComparison.OrdinalIgnoreCase))
            : File.ReadAllText(ListFiles.ProgressPath(game, user)).Contains(file, StringComparison.OrdinalIgnoreCase);
    }

    public void RenameList(GoalListDefinition list, string name)
    {
        Require(name, "A list needs a name.");
        Edit(list, p => p.Set(["name"], name.Trim()));
    }

    /// <summary>To the Recycle Bin. Progress stays, so restoring the file brings everything back.</summary>
    public void DeleteList(GoalListDefinition list) => recycleBin.Delete(list.Path);

    /// <summary>Gives this playthrough its own copy of a shared list, which takes the shared one's place here.</summary>
    public void MakeOwn(GoalListDefinition list)
    {
        var target = System.IO.Path.Combine(ListFiles.OwnLists(game, playthrough), list.File + ListFiles.Extension);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        File.Copy(list.Path, target);
    }

    /// <summary>Makes this playthrough's own list one that every playthrough uses.</summary>
    public void MakeShared(GoalListDefinition list)
    {
        var target = System.IO.Path.Combine(ListFiles.SharedLists(game), list.File + ListFiles.Extension);
        if (File.Exists(target))
            throw new IOException($"The other playthroughs already have a shared \"{ListFiles.LoadList(target, true).Name}\" that this list replaces here. Delete this one to go back to it.");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        File.Move(list.Path, target);
    }

    // ---- entries ----

    /// <summary>Adds an entry, with " 2", " 3"... when the title is taken. Returns the title it got.</summary>
    public string AddEntry(GoalListDefinition list, string title, ListLink? link = null, string? card = null, string? lookup = null) => Whole(() =>
    {
        Require(title, "An entry needs a title.");
        title = Names.Clean(title);
        var unique = title;
        Edit(list, p =>
        {
            for (var n = 2; Find(p, ["entries"], "title", unique) >= 0; n++) unique = $"{title} {n}";
            p.Append(["entries"], [new("title", unique), new("card", card), new("lookup", string.IsNullOrWhiteSpace(lookup) || Names.Same(lookup, unique) ? null : Names.Clean(lookup))]);
            if (link is not null) p.Append(["entries", Count(p, "entries") - 1, "links"], LinkItem(link));
        });
        // A record left from an earlier entry with this title is taken over, as it always was.
        if (!ListFiles.LoadProgress(game, playthrough).Entries.Any(e => Matches(e, list.File, unique)))
            PutState(playthrough, new GoalProgress(list.File, unique, GoalPlace.Working, Today));
        return unique;
    });

    public void RenameEntry(GoalListDefinition list, string title, string newTitle) => Whole(() =>
    {
        Require(newTitle, "An entry needs a title.");
        newTitle = newTitle.Trim();
        var users = Names.Same(title, newTitle) ? [] : UsersOf(list);
        RequireReadable(users);
        if (users.Count > 0 && list.Entries.Any(e => Names.Same(e.Title, newTitle))) throw new ArgumentException($"There's already an entry called \"{newTitle}\".");
        foreach (var user in users)
        {
            var progress = ListFiles.LoadProgress(game, user);
            if (progress.Entries.LastOrDefault(e => Matches(e, list.File, title)) is { } old) PutState(user, old with { List = list.File, Title = newTitle });
            foreach (var part in PartsOf(progress, list.File, title)) SetHave(user, part with { Goal = newTitle }, progress.Of(part), progress.DateOf(part));
        }
        Edit(list, p =>
        {
            p.Set(["entries", Entry(p, title), "title"], newTitle);
            EveryInclude(p, title, newTitle);
        });
        foreach (var user in users) ForgetEntry(user, list.File, title);
    });

    private static List<ItemKey> PartsOf(Progress progress, string list, string title) =>
        progress.Held.Where(n => n.IsPart && string.Equals(n.List, list, StringComparison.OrdinalIgnoreCase) && Names.Same(n.Goal!, title)).ToList();

    /// <summary>Renames an entry in what includes it, or takes it out.</summary>
    private static void EveryInclude(YamlPatcher p, string title, string? newTitle)
    {
        for (var i = 0; i < Count(p, "entries"); i++)
        {
            var titles = IncludesOf(p, i);
            if (titles.Any(t => Names.Same(t, title)))
                SetIncludes(p, i, titles.Select(t => Names.Same(t, title) ? newTitle : t).OfType<string>().DistinctBy(Names.Key).ToList());
        }
    }

    private static List<string> IncludesOf(YamlPatcher p, int entry) =>
        p.Node(["entries", entry, "includes"]) is { Kind: YamlNodeKind.Sequence } list ? list.Items.Select(i => i.Value?.Trim() ?? "").Where(t => t.Length > 0).ToList() : [];

    private static void SetIncludes(YamlPatcher p, int entry, IReadOnlyList<string> titles)
    {
        if (titles.Count == 0) p.Remove(["entries", entry, "includes"]); else p.Set(["entries", entry, "includes"], titles);
    }

    /// <summary>
    /// Takes the entry out, along with where it stood and its parts. What else the player holds stays. When it was the
    /// only one ever started, the rest stay in Later rather than all being open again.
    /// </summary>
    public void RemoveEntry(GoalListDefinition list, string title) => Whole(() =>
    {
        var users = UsersOf(list);
        RequireReadable(users);
        Edit(list, p =>
        {
            p.Remove(["entries", Entry(p, title)]);
            EveryInclude(p, title, null);
        });
        foreach (var user in users) ForgetEntry(user, list.File, title);
    });

    /// <summary>Moves an entry to the end of another list, as it's written, with where it stands in every playthrough.</summary>
    public void MoveEntryTo(GoalListDefinition list, string title, GoalListDefinition to) => Whole(() =>
    {
        if (string.Equals(list.Path, to.Path, StringComparison.OrdinalIgnoreCase)) return;
        if (!File.Exists(list.Path) || !File.Exists(to.Path)) throw new GameChangedException();
        (list, to) = (ListFiles.LoadList(list.Path, list.Shared), ListFiles.LoadList(to.Path, to.Shared));
        if (new[] { list, to }.FirstOrDefault(l => !l.Readable) is { } broken) throw new IOException($"{broken.Problems[0]} Fix that first; nothing was changed.");
        var entry = list.Entries.FirstOrDefault(e => Names.Same(e.Title, title)) ?? throw new GameChangedException();
        if (to.Entries.Any(e => Names.Same(e.Title, title))) throw new ArgumentException($"\"{to.Name}\" already has an entry called \"{entry.Title}\".");
        if (entry.Includes.Count > 0 || list.Entries.Any(e => e.Includes.Any(t => Names.Same(t, title))))
            throw new ArgumentException($"\"{entry.Title}\" is together with another goal in \"{list.Name}\", and goals only include others in their own list. Take it out of what's included first, or give both a card in Reference.");
        var (users, there) = (UsersOf(list), UsersOf(to));
        if (users.Any(u => !there.Contains(u, StringComparer.OrdinalIgnoreCase))) throw new ArgumentException($"Not every playthrough that uses \"{list.Name}\" uses \"{to.Name}\" too, so the others would lose \"{entry.Title}\".");
        RequireReadable(there);
        (IReadOnlyList<string>, int) taken = default;
        Edit(list, p => taken = p.Take(["entries", Entry(p, title)]));
        Edit(to, p => p.Put(["entries"], taken));
        // What's left there of an earlier entry with this title isn't about this one.
        foreach (var user in there) ForgetEntry(user, to.File, title);
        foreach (var user in users)
        {
            var progress = ListFiles.LoadProgress(game, user);
            var from = new Tracker([list], progress);
            if (from.Status.FindProgress(list, entry) is { } was) PutState(user, was with { List = to.File, Title = entry.Title });
            foreach (var part in PartsOf(progress, list.File, title)) SetHave(user, part with { List = to.File }, progress.Of(part), progress.DateOf(part));
            ForgetEntry(user, list.File, title);
        }
    });

    /// <summary>Connects an entry to a card, or with null takes the connection away.</summary>
    public void SetCard(GoalListDefinition list, string title, string? card) => SetOrRemove(list, title, "card", card);

    /// <summary>Sets the name the entry is looked up by. Its own title needs no mention.</summary>
    public void SetLookup(GoalListDefinition list, string title, string? name) =>
        SetOrRemove(list, title, "lookup", string.IsNullOrWhiteSpace(name) || Names.Same(name, title) ? null : Names.Clean(name));

    private static void SetOrRemove(GoalListDefinition list, string title, string key, string? value) => Edit(list, p =>
    {
        object[] path = ["entries", Entry(p, title), key];
        if (value is null) p.Remove(path); else p.Set(path, value);
    });

    /// <summary>Makes one entry part of another in the same list.</summary>
    public void Include(GoalListDefinition list, string title, string smaller) => Edit(list, p =>
    {
        var (at, name) = (Entry(p, title), Value(p, "entries", Entry(p, smaller), "title")!);
        var titles = IncludesOf(p, at);
        if (!titles.Any(t => Names.Same(t, smaller))) SetIncludes(p, at, [.. titles, name]);
    });

    public void Exclude(GoalListDefinition list, string title, string smaller) => Edit(list, p =>
    {
        var at = Entry(p, title);
        SetIncludes(p, at, IncludesOf(p, at).Where(t => !Names.Same(t, smaller)).ToList());
    });

    public void MoveEntry(GoalListDefinition list, string title, int by) => Edit(list, p =>
    {
        var from = Entry(p, title);
        var to = Math.Clamp(from + by, 0, Count(p, "entries") - 1);
        if (to != from) p.Move(["entries"], from, to);
    });

    public void SetNotes(GoalListDefinition list, string title, string notes) => Edit(list, p =>
    {
        object[] path = ["entries", Entry(p, title), "notes"];
        if (string.IsNullOrWhiteSpace(notes)) p.Remove(path);
        else p.Set(path, notes.Trim().Replace("\r\n", "\n"));
    });

    /// <summary>Adds a link to an entry, or to one of its needs. The same address isn't added twice.</summary>
    public void AddLink(GoalListDefinition list, string title, string? need, ListLink link)
    {
        if (!GameLibrary.IsWebUrl(link.Url)) throw new ArgumentException("A link has to start with http:// or https://.");
        Edit(list, p =>
        {
            var path = Owner(p, title, need).Append("links").ToList();
            if (LinkIndex(p, path, link) < 0) p.Append(path, LinkItem(link));
        });
    }

    public void RemoveLink(GoalListDefinition list, string title, string? need, ListLink link) => Edit(list, p =>
    {
        var path = Owner(p, title, need).Append("links").ToList();
        if (LinkIndex(p, path, link) is var i and >= 0) p.Remove([.. path, i]);
    });

    /// <summary>Moves a link of a goal, or of one of its needs, to another goal, also one in another list.</summary>
    public void MoveLinkTo(GoalListDefinition list, string title, string? need, ListLink link, GoalListDefinition to, string target) => Whole(() =>
    {
        if (list.Path != to.Path)
        {
            (IReadOnlyList<string>, int) taken = default;
            Edit(list, p =>
            {
                var links = Owner(p, title, need).Append("links").ToList();
                if (LinkIndex(p, links, link) is not (var at and >= 0)) throw new GameChangedException();
                taken = p.Take([.. links, at]);
            });
            Edit(to, p =>
            {
                var goal = Owner(p, target, null).Append("links").ToList();
                if (LinkIndex(p, goal, link) < 0) p.Put(goal, taken);
            });
            return;
        }
        Edit(list, p =>
        {
            var links = Owner(p, title, need).Append("links").ToList();
            var goal = Owner(p, target, null).Append("links").ToList();
            if (LinkIndex(p, links, link) is not (var at and >= 0)) throw new GameChangedException();
            if (LinkIndex(p, goal, link) >= 0) p.Remove([.. links, at]); else p.MoveTo([.. links, at], goal);
        });
    });

    /// <summary>Gives a link another title or address, where it is.</summary>
    public void UpdateLink(GoalListDefinition list, string title, string? need, ListLink link, ListLink changed)
    {
        if (!GameLibrary.IsWebUrl(changed.Url)) throw new ArgumentException("A link has to start with http:// or https://.");
        Edit(list, p =>
        {
            var links = Owner(p, title, need).Append("links").ToList();
            var at = LinkIndex(p, links, link);
            if (at < 0) throw new GameChangedException();
            for (var i = 0; i < CountAt(p, links); i++)
                if (i != at && changed.Url != link.Url && LinkAt(p, links, i).Url == changed.Url) throw new ArgumentException($"\"{need ?? title}\" already has a link to that page.");
            object[] path = [.. links, at];
            if (p.Node(path) is { Kind: YamlNodeKind.Scalar }) p.NameItem(path, "url");
            if (changed.Url != link.Url) p.Set([.. path, "url"], changed.Url);
            var name = Names.Clean(changed.Title ?? "");
            // An emptied title stays as "", since its line usually holds the list dash too.
            if (name.Length > 0 || p.Node([.. path, "title"]) is not null) p.Set([.. path, "title"], name);
        });
    }

    public void MoveLink(GoalListDefinition list, string title, string? need, ListLink link, int by) => Edit(list, p =>
    {
        var links = Owner(p, title, need).Append("links").ToList();
        var from = LinkIndex(p, links, link);
        if (from < 0) throw new GameChangedException();
        var to = Math.Clamp(from + by, 0, CountAt(p, links) - 1);
        if (to != from) p.Move(links, from, to);
    });

    // ---- needs ----

    /// <summary>Adds a need. Its kind is the one the name already has in this game, if any. A part has its own.</summary>
    public void AddNeed(GoalListDefinition list, string title, string name, int? amount, bool usedUp, bool part = false, bool nice = false)
    {
        Require(name, "A need has to have a name.");
        RequireAmount(amount);
        if (!part) usedUp = KindOf(name) ?? usedUp;
        Edit(list, p =>
        {
            var entry = Entry(p, title);
            if (NeedIndex(p, entry, name) >= 0) throw new ArgumentException($"\"{title}\" already needs \"{name.Trim()}\". Change its amount instead.");
            p.Append(["entries", entry, "needs"], NeedItem(new Requirement(name, amount, usedUp, []) { GoalSpecific = part, Optional = nice }));
        });
    }

    private static KeyValuePair<string, object?>[] NeedItem(Requirement need) =>
        [new("name", need.Name.Trim()), new("amount", need.Amount), new("part", need.GoalSpecific ? true : null), new("nice", need.Optional ? true : null), new("usedUp", need.Consumed ? true : null)];

    private bool? KindOf(string name) => new Tracker(ListFiles.AllLists(game), NoProgress).Requirements.IsConsumed(name);

    public void SetAmount(GoalListDefinition list, string title, string need, int? amount)
    {
        RequireAmount(amount);
        Edit(list, p =>
        {
            object[] path = [.. NeedPath(p, title, need), "amount"];
            if (amount is null) p.Remove(path); else p.Set(path, amount.Value);
        });
    }

    public void MoveNeed(GoalListDefinition list, string title, string need, int by) => Edit(list, p =>
    {
        var entry = Entry(p, title);
        var from = NeedIndex(p, entry, need);
        if (from < 0) throw new GameChangedException();
        object[] needs = ["entries", entry, "needs"];
        var to = Math.Clamp(from + by, 0, CountAt(p, needs) - 1);
        if (to != from) p.Move(needs, from, to);
    });

    /// <summary>Takes a need out. What's had of it stays, except for a part, which is nothing without its entry.</summary>
    public void RemoveNeed(GoalListDefinition list, string title, string need) => Whole(() =>
    {
        var users = NeedOf(list, title, need).GoalSpecific ? UsersOf(list) : [];
        RequireReadable(users);
        Edit(list, p => p.Remove(NeedPath(p, title, need)));
        MoveHave(users, new ItemKey(need, list.File, title), null);
    });

    /// <summary>As the file is now.</summary>
    private static Requirement NeedOf(GoalListDefinition list, string title, string need)
    {
        if (!File.Exists(list.Path)) throw new GameChangedException();
        return ListFiles.LoadList(list.Path, list.Shared).Entries.FirstOrDefault(e => Names.Same(e.Title, title))?.Needs.FirstOrDefault(n => Names.Same(n.Name, need)) ?? throw new GameChangedException();
    }

    /// <summary>Gives what's had of one thing to another, or drops it.</summary>
    private void MoveHave(IEnumerable<string> users, ItemKey from, ItemKey? to)
    {
        foreach (var user in from == to ? [] : users)
        {
            var progress = ListFiles.LoadProgress(game, user);
            if (progress.Of(from) == 0) continue;
            EditProgress(user, p =>
            {
                if (to is not null) PutHave(p, to, Math.Max(progress.Of(from), progress.Of(to)), Day.Later(progress.DateOf(from), progress.DateOf(to)));
                PutHave(p, from, 0, null);
            });
        }
    }

    /// <summary>Sets whether the entry can be finished without it.</summary>
    public void SetNice(GoalListDefinition list, string title, string need, bool nice) => Edit(list, p => Mark(p, NeedPath(p, title, need), "nice", nice));

    private static void Mark(YamlPatcher p, object[] path, string key, bool on)
    {
        if (on) p.Set([.. path, key], true); else p.Remove([.. path, key]);
    }

    /// <summary>
    /// Makes a need a part of its entry alone, or one that's shared by name again. What's had goes along, unless another
    /// entry needs the name too: then it was had for that one as well, and stays where it is.
    /// </summary>
    public void SetPart(GoalListDefinition list, string title, string need, bool part) => Whole(() =>
    {
        var now = NeedOf(list, title, need);
        if (now.GoalSpecific == part) return;
        var users = UsersOf(list);
        RequireReadable(users);
        var others = ListFiles.AllLists(game).Any(l => l.Entries.Any(e => !(string.Equals(l.Path, list.Path, StringComparison.OrdinalIgnoreCase) && Names.Same(e.Title, title)) && e.Needs.Any(n => !n.GoalSpecific && Names.Same(n.Name, need))));
        var kind = KindOf(need);
        Edit(list, p =>
        {
            var path = NeedPath(p, title, need);
            Mark(p, path, "part", part);
            if (kind is { } usedUp) Mark(p, path, "usedUp", usedUp);
        });
        ItemKey own = new(now.Name, list.File, title), shared = now.Name;
        if (!part) MoveHave(users, own, shared);
        else if (!others) MoveHave(users, shared, own);
    });

    /// <summary>Makes every change between two versions of a need, or none when one of them can't be made.</summary>
    /// <param name="was">What it was when the change was asked for. What's the same in both is left as the file has it now.</param>
    /// <param name="everywhere">A new name is for every entry that needs it, not only this one.</param>
    public void ChangeNeed(GoalListDefinition list, string title, RequirementChange was, RequirementChange to, bool everywhere) => Whole(() =>
    {
        var name = was.Name;
        // While it's a part, a new name is this entry's alone.
        if (to.GoalSpecific && !was.GoalSpecific) SetPart(list, title, name, true);
        if (to.Name.Trim() != name)
        {
            if (!everywhere || NeedOf(list, title, name).GoalSpecific) RenameNeedHere(list, title, name, to.Name); else RenameNeed(name, to.Name);
            name = to.Name.Trim();
        }
        if (!to.GoalSpecific && was.GoalSpecific) SetPart(list, title, name, false);
        if (to.Amount != was.Amount) SetAmount(list, title, name, to.Amount);
        if (to.Optional != was.Optional) SetNice(list, title, name, to.Optional);
        if (to.Consumed != was.Consumed) SetUsedUp(list, title, name, to.Consumed);
    });

    /// <summary>Moves a need, with its links, to another entry of the same list.</summary>
    public void MoveNeedTo(GoalListDefinition list, string title, string need, string target) => Whole(() =>
    {
        var moving = NeedOf(list, title, need);
        if (Names.Same(title, target)) return;
        var users = moving.GoalSpecific ? UsersOf(list) : [];
        RequireReadable(users);
        Edit(list, p =>
        {
            var to = Entry(p, target);
            if (NeedIndex(p, to, need) >= 0) throw new ArgumentException($"\"{target}\" already needs \"{moving.Name}\".");
            if (Entry(p, title) is var at && NeedIndex(p, at, need) is var i and >= 0) p.MoveTo(["entries", at, "needs", i], ["entries", to, "needs"]);
            else throw new GameChangedException();
        });
        MoveHave(users, new ItemKey(moving.Name, list.File, title), new ItemKey(moving.Name, list.File, target));
    });

    /// <summary>Changes whether something is used up, everywhere it's needed. One name is one thing across the game.</summary>
    public void SetUsedUp(string name, bool usedUp) => EveryNeed(name, (p, path) => Mark(p, path, "usedUp", usedUp));

    /// <summary>The same for one entry's need: a part has a kind of its own.</summary>
    public void SetUsedUp(GoalListDefinition list, string title, string need, bool usedUp)
    {
        if (NeedOf(list, title, need).GoalSpecific) Edit(list, p => Mark(p, NeedPath(p, title, need), "usedUp", usedUp));
        else SetUsedUp(need, usedUp);
    }

    /// <summary>Renames something in every list of the game, and in what each playthrough has. Returns how many entries changed.</summary>
    public int RenameNeed(string name, string newName) => Whole(() =>
    {
        Require(newName, "A need has to have a name.");
        newName = newName.Trim();
        var sameKey = Names.Same(name, newName);
        if (!sameKey && KindOf(newName) is not null)
            throw new ArgumentException($"Something called \"{newName}\" is already needed in this game. To use that one, add it and remove \"{name}\".");
        var users = sameKey ? [] : ListFiles.Playthroughs(game).Select(p => p.Folder).ToList();
        RequireReadable(users);
        // A list that can't be read may need it too, and would be left with the old name.
        if (ListFiles.AllLists(game).FirstOrDefault(l => !l.Readable) is { } broken) throw new IOException($"{broken.Problems[0]} Fix that first; nothing was changed.");
        foreach (var user in users)
        {
            var progress = ListFiles.LoadProgress(game, user);
            // The new name may be held already, left over from something nothing needs.
            if (progress.Of(name) is var amount and > 0)
                SetHave(user, newName, Math.Max(amount, progress.Of(newName)), Day.Later(progress.DateOf(name), progress.DateOf(newName)));
        }
        var changed = EveryNeed(name, (p, path) => p.Set([.. path, "name"], newName));
        foreach (var user in users)
        {
            if (ListFiles.LoadProgress(game, user).Of(name) > 0) SetHave(user, name, 0, null);
            RenameSpent(user, name, newName);
        }
        new TermFile(game).Rename(name, newName);
        return changed;
    });

    /// <summary>In what was used up on finished entries, except where the name is the entry's own part.</summary>
    private void RenameSpent(string user, string name, string newName)
    {
        var lists = ListFiles.Lists(game, user);
        foreach (var state in ListFiles.LoadProgress(game, user).Entries.Where(e => e.Spent.Any(s => Names.Same(s.Name, name))))
        {
            var needs = lists.FirstOrDefault(l => string.Equals(l.File, state.List, StringComparison.OrdinalIgnoreCase))?.Entries.FirstOrDefault(e => Names.Same(e.Title, state.Title))?.Needs;
            if (needs?.Any(n => n.GoalSpecific && Names.Same(n.Name, name)) != true) PutState(user, Respent(state, name, newName));
        }
    }

    private static GoalProgress Respent(GoalProgress state, string name, string newName) =>
        state with { Spent = state.Spent.Select(s => Names.Same(s.Name, name) ? s with { Name = newName } : s).ToList() };

    /// <summary>
    /// Renames a need in one entry only, which makes it another thing: the new name's kind applies, and what's had stays
    /// with the old name. A part stays what it is, with what's had of it.
    /// </summary>
    public void RenameNeedHere(GoalListDefinition list, string title, string name, string newName) => Whole(() =>
    {
        Require(newName, "A need has to have a name.");
        newName = newName.Trim();
        var part = NeedOf(list, title, name).GoalSpecific;
        var kind = part ? null : KindOf(newName);
        var users = UsersOf(list);
        RequireReadable(users);
        Edit(list, p =>
        {
            if (!Names.Same(name, newName) && NeedIndex(p, Entry(p, title), newName) >= 0) throw new ArgumentException($"\"{title}\" already needs \"{newName}\".");
            var path = NeedPath(p, title, name);
            p.Set([.. path, "name"], newName);
            if (kind is { } usedUp) Mark(p, path, "usedUp", usedUp);
        });
        if (part) MoveHave(users, new ItemKey(name, list.File, title), new ItemKey(newName, list.File, title));
        foreach (var user in users)
            if (ListFiles.LoadProgress(game, user).Entries.LastOrDefault(e => Matches(e, list.File, title)) is { Spent.Count: > 0 } state) PutState(user, Respent(state, name, newName));
    });

    /// <summary>
    /// Turns entries into needs of one goal in the same list: a new entry where the first of them was, or
    /// one that's there. Links come along, notes go to the goal's, and a finished entry becomes
    /// something that's had, in each playthrough.
    /// </summary>
    public Grouped Group(GoalListDefinition list, IReadOnlyList<string> titles, string goal) => Whole(() =>
    {
        Require(goal, "The goal needs a name.");
        goal = Names.Clean(goal);
        if (titles.Count == 0) throw new ArgumentException("Pick at least one entry.");
        if (titles.Any(t => Names.Same(t, goal))) throw new ArgumentException($"\"{goal}\" can't be its own goal. Leave it out, or give the goal another name.");
        // As the file is now: the entries may have been changed since they were shown.
        var now = ListFiles.LoadList(list.Path, list.Shared);
        if (!now.Readable) throw new IOException($"{now.Problems[0]} Fix that first; nothing was changed.");
        var moving = now.Entries.Where(e => titles.Any(t => Names.Same(t, e.Title))).ToList();
        if (moving.Count != titles.Count) throw new GameChangedException();
        if (moving.FirstOrDefault(e => e.Needs.Count > 0) is { } nested) throw new ArgumentException($"\"{nested.Title}\" has needs of its own, so it can't become one.");
        if (moving.FirstOrDefault(e => e.Card is not null) is { } carded) throw new ArgumentException($"\"{carded.Title}\" has a card in Reference, so it can't become a need. Include it in the goal instead.");
        if (moving.FirstOrDefault(e => e.Includes.Count > 0) is { } bigger) throw new ArgumentException($"\"{bigger.Title}\" includes other goals, so it can't become a need.");
        var users = UsersOf(now);
        RequireReadable(users);
        var existed = now.Entries.Any(e => Names.Same(e.Title, goal));
        var kinds = moving.ToDictionary(e => e, e => KindOf(e.Title));
        var paths = users.Select(u => ListFiles.ProgressPath(game, u)).Where(File.Exists).Append(list.Path).ToList();
        var before = paths.Select(File.ReadAllBytes).ToList();

        // What's had goes in first and the entries' own progress comes out last, so a failure in between loses nothing.
        foreach (var user in users)
        {
            var track = new Tracker([now], ListFiles.LoadProgress(game, user));
            foreach (var entry in moving.Where(e => track.Status.IsFinished(now, e)))
                SetHave(user, entry.Title, Math.Max(1, track.Requirements.GetAmountHeld(entry.Title)), Day.Later(track.State.DateOf(entry.Title), track.Status.FindProgress(now, entry)?.Date));
        }
        Edit(now, p =>
        {
            if (Find(p, ["entries"], "title", goal) < 0)
            {
                var first = moving.Min(e => Entry(p, e.Title));
                p.Append(["entries"], [new("title", goal)]);
                if (Count(p, "entries") - 1 is var last && last != first) p.Move(["entries"], last, first);
            }
            foreach (var entry in moving)
            {
                var at = Entry(p, goal);
                if (NeedIndex(p, at, entry.Title) < 0) p.Append(["entries", at, "needs"], [new("name", entry.Title), new("usedUp", kinds[entry] == true ? true : null)]);
                if (entry.Links.Count == 0) continue;
                List<object> links = [.. NeedPath(p, goal, entry.Title), "links"];
                foreach (var link in entry.Links) if (LinkIndex(p, links, link) < 0) p.Append(links, LinkItem(link));
            }
            var notes = moving.Where(e => !string.IsNullOrWhiteSpace(e.Notes)).Select(e => $"{e.Title}: {e.Notes.Trim()}").ToList();
            if (notes.Count > 0)
            {
                object[] path = ["entries", Entry(p, goal), "notes"];
                p.Set(path, string.Join("\n", notes.Prepend(Value(p, path)?.Trim() ?? "").Where(n => n.Length > 0)).Replace("\r\n", "\n"));
            }
            foreach (var entry in moving)
            {
                p.Remove(["entries", Entry(p, entry.Title)]);
                EveryInclude(p, entry.Title, null);
            }
        });
        foreach (var user in users)
        {
            var track = new Tracker([now], ListFiles.LoadProgress(game, user));
            // The goal is worked on if any of them was; a new one made only of what's in Later goes there too. A finished one stays finished.
            var state = track.State.Entries.LastOrDefault(e => Matches(e, now.File, goal));
            var places = moving.Select(e => track.Status.GetPlace(now, e)).ToList();
            var place = !existed && places.Contains(GoalPlace.Later) && !places.Contains(GoalPlace.Working) ? GoalPlace.Later : GoalPlace.Working;
            if (state is null) PutState(user, new GoalProgress(now.File, goal, place, Today));
            else if (places.Contains(GoalPlace.Working) && state.Place == GoalPlace.Later) PutState(user, state with { Place = GoalPlace.Working });
            else if (place == GoalPlace.Later && state.Place == GoalPlace.Working) PutState(user, state with { Place = GoalPlace.Later, OddPlace = null });
            foreach (var entry in moving) ForgetEntry(user, list.File, entry.Title);
        }
        return new Grouped(goal, paths.Select((path, i) => (path, before[i], File.ReadAllBytes(path))).ToList());
    });

    /// <summary>Puts the files back as they were, unless one has changed since.</summary>
    public void Undo(Grouped grouped)
    {
        if (grouped.Files.Any(f => !File.Exists(f.Path) || !File.ReadAllBytes(f.Path).AsSpan().SequenceEqual(f.After))) throw new GameChangedException();
        foreach (var (path, before, after) in grouped.Files.Where(f => !f.Before.AsSpan().SequenceEqual(f.After)))
        {
            var (text, format) = TextFile.Decode(before);
            TextFile.Write(path, text, format);
        }
    }

    private static bool Needs(GoalListDefinition list, string name) => list.Entries.Any(e => e.Needs.Any(n => !n.GoalSpecific && Names.Same(n.Name, name)));

    private int EveryNeed(string name, Action<YamlPatcher, object[]> change)
    {
        var changed = 0;
        foreach (var list in ListFiles.AllLists(game).Where(l => Needs(l, name)))
            Edit(list, p =>
            {
                for (var e = 0; e < Count(p, "entries"); e++)
                {
                    var any = false;
                    for (var n = 0; n < CountAt(p, ["entries", e, "needs"]); n++)
                    {
                        if (!Names.Same(NeedName(p, e, n), name) || p.Node(["entries", e, "needs", n]) is { } node && ListFiles.Flag(node, "part")) continue;
                        change(p, MappingNeed(p, e, n));
                        any = true;
                    }
                    if (any) changed++;
                }
            });
        return changed;
    }

    // ---- progress ----

    /// <summary>Sets how many are had. Going up is dated today; going down leaves the date.</summary>
    public void SetHave(ItemKey need, int amount)
    {
        var before = ListFiles.LoadProgress(game, playthrough);
        SetHave(need, amount, amount > before.Of(need) ? Today : before.DateOf(need));
    }

    /// <summary>Sets how many are had, and the day that was, to put back what was there.</summary>
    public void SetHave(ItemKey need, int amount, DateOnly? date) => SetHave(playthrough, need, amount, date);

    private void SetHave(string user, ItemKey need, int amount, DateOnly? date) => EditProgress(user, p => PutHave(p, need, amount, date));

    private static void PutHave(YamlPatcher p, ItemKey need, int amount, DateOnly? date)
    {
        var count = Count(p, "have");
        var found = -1;
        for (var i = count - 1; i >= 0; i--)
        {
            if (p.Node(["have", i]) is not { } node || HaveAt(node) != need) continue;
            // One line per thing: a repeat, a plain name, or something no longer had comes out.
            if (found >= 0 || amount <= 0 || node.Kind == YamlNodeKind.Scalar) p.Remove(["have", i]);
            else found = i;
        }
        if (amount <= 0) return;
        if (found < 0) p.Append(["have"], [new("name", need.Name.Trim()), new("list", need.List), new("goal", need.Goal?.Trim()), new("amount", amount == 1 ? null : amount), new("date", date is { } day ? Day.Text(day) : null)]);
        else
        {
            if (amount > 1) p.Set(["have", FindHave(p, need), "amount"], amount);
            else p.Remove(["have", FindHave(p, need), "amount"]);
            PutDate(p, ["have", FindHave(p, need), "date"], date);
        }
    }

    /// <summary>What a line says is had. Null for one that's written wrong.</summary>
    private static ItemKey? HaveAt(YamlNodeInfo node)
    {
        var name = node.Kind == YamlNodeKind.Scalar ? node.Value : ListFiles.Text(node, "name");
        var (list, goal) = (ListFiles.Filled(node, "list"), ListFiles.Filled(node, "goal"));
        return string.IsNullOrWhiteSpace(name) || list is null != goal is null ? null : new ItemKey(name.Trim(), list, goal);
    }

    private static void PutDate(YamlPatcher p, object[] path, DateOnly? date)
    {
        if (date is { } day) p.Set(path, Day.Text(day));
        else if (p.Node(path) is not null) p.Remove(path);
    }

    private static int FindHave(YamlPatcher p, ItemKey need) => p.Node(["have"])!.Items.ToList().FindIndex(i => HaveAt(i) == need);

    /// <summary>
    /// Records whether an entry is done. One that isn't finished anymore is worked on, and needs everything again,
    /// also what it used up.
    /// </summary>
    public void SetState(GoalListDefinition list, string title, bool done)
    {
        var progress = ListFiles.LoadProgress(game, playthrough);
        var before = progress.Entries.LastOrDefault(e => Matches(e, list.File, title));
        var same = before is not null && before.Done == done;
        PutState(playthrough, (before ?? new GoalProgress(list.File, title, GoalPlace.Working)) with
        {
            Place = done ? GoalPlace.Finished : GoalPlace.Working, OddPlace = null, Date = same ? before!.Date : Today, Spent = done && before is not null ? before.Spent : [],
        });
    }

    private static string? PlaceText(GoalProgress state) => state.OddPlace is { } odd ? odd.Length == 0 ? null : odd : state.Place.ToString().ToLowerInvariant();

    private void PutState(string user, GoalProgress state) => EditProgress(user, p => PutState(p, state));

    private static void PutState(YamlPatcher p, GoalProgress state)
    {
        var found = -1;
        for (var i = Count(p, "entries") - 1; i >= 0; i--)
        {
            if (!IsFor(p, i, state.List, state.Title)) continue;
            if (found >= 0) { p.Remove(["entries", i]); found--; }   // the later of two is the one that counts
            else found = i;
        }
        if (found < 0)
        {
            p.Append(["entries"], [new("list", state.List), new("title", state.Title.Trim()), new("place", PlaceText(state)), new("date", state.Date is { } day ? Day.Text(day) : null)]);
            found = Count(p, "entries") - 1;
        }
        else
        {
            // In place, so a comment on it stays.
            if (PlaceText(state) is { } place) p.Set(["entries", found, "place"], place); else p.Remove(["entries", found, "place"]);
            PutDate(p, ["entries", found, "date"], state.Date);
        }
        object[] spent = ["entries", found, "spent"];
        if (p.Node(spent) is not null) p.Remove(spent);
        foreach (var s in state.Spent) p.Append(spent, [new("name", s.Name), new("amount", s.Amount)]);
    }

    private static void RemoveState(YamlPatcher p, string list, string title)
    {
        for (var i = Count(p, "entries") - 1; i >= 0; i--)
            if (IsFor(p, i, list, title)) p.Remove(["entries", i]);
    }

    /// <summary>Ticks an entry, and takes what it requires and uses up off what's had. One write, so it's all or nothing.</summary>
    public Finished Finish(GoalListDefinition list, string title)
    {
        var track = Read();
        var (current, entry) = EntryIn(track, list, title);
        var before = track.Status.FindProgress(current, entry);
        if (track.Status.IsFinished(current, entry)) return new Finished(current, entry.Title, [], before);
        var spent = track.Requirements.GetRequired(entry).Where(n => n.Consumed)
            .Select(n => (n.Item, Amount: Math.Min(n.Count, track.Requirements.GetAmountHeld(n.Item)), Date: track.State.DateOf(n.Item))).Where(n => n.Amount > 0).ToList();
        EditProgress(playthrough, p =>
        {
            foreach (var (need, amount, got) in spent) PutHave(p, need, track.Requirements.GetAmountHeld(need) - amount, got);
            PutState(p, (before ?? new GoalProgress(current.File, entry.Title, GoalPlace.Working)) with { Place = GoalPlace.Finished, OddPlace = null, Date = Today });
        });
        return new Finished(current, entry.Title, spent, before);
    }

    private Tracker Read() => new(ListFiles.Lists(game, playthrough), ListFiles.LoadProgress(game, playthrough));

    private static (GoalListDefinition List, GoalDefinition Entry) EntryIn(Tracker track, GoalListDefinition list, string title) =>
        track.Lists.FirstOrDefault(l => string.Equals(l.Path, list.Path, StringComparison.OrdinalIgnoreCase)) is { } current
        && current.Entries.FirstOrDefault(e => Names.Same(e.Title, title)) is { } entry ? (current, entry) : throw new GameChangedException();

    /// <summary>Gives back what finishing took. What was had or spent since still counts.</summary>
    public void Undo(Finished finished)
    {
        var now = ListFiles.LoadProgress(game, playthrough);
        EditProgress(playthrough, p =>
        {
            foreach (var (need, amount, date) in finished.Spent)
                PutHave(p, need, (int)Math.Min(int.MaxValue, (long)now.Of(need) + amount), Day.Later(date, now.DateOf(need)));
            PutState(p, finished.Before ?? new GoalProgress(finished.List.File, finished.Title, GoalPlace.Working));
        });
    }

    /// <summary>
    /// Got something that's nice to have for goals that are finished: it's used up on them, and what's left of the
    /// amount is had.
    /// </summary>
    public void Spend(ItemShortfall need, int amount)
    {
        var progress = ListFiles.LoadProgress(game, playthrough);
        EditProgress(playthrough, p =>
        {
            var left = amount;
            foreach (var (list, title, takes) in need.ForFinished)
            {
                var state = progress.Entries.LastOrDefault(e => Matches(e, list.File, title)) ?? throw new GameChangedException();
                var before = state.Spent.Where(s => Names.Same(s.Name, need.Item.Name)).Sum(s => s.Amount);
                PutState(p, state with { Spent = [.. state.Spent.Where(s => !Names.Same(s.Name, need.Item.Name)), new SpentNeed(need.Item.Name, before + takes)] });
                left -= takes;
            }
            PutHave(p, need.Item, Math.Max(0, left), left > progress.Of(need.Item) ? Today : progress.DateOf(need.Item));
        });
    }

    /// <summary>Takes back that something was used up on a finished entry, for a tick that was a mistake.</summary>
    public void Unspend(GoalListDefinition list, string title, string need)
    {
        if (ListFiles.LoadProgress(game, playthrough).Entries.LastOrDefault(e => Matches(e, list.File, title)) is { } state)
            PutState(playthrough, state with { Spent = state.Spent.Where(s => !Names.Same(s.Name, need)).ToList() });
    }

    // ---- working on, later ----

    /// <summary>Takes entries out of Later.</summary>
    public Started Start(IReadOnlyList<(GoalListDefinition List, string Title)> goals)
    {
        var track = Read();
        var changes = GameFiles.Change(game, () => EditProgress(playthrough, p =>
        {
            foreach (var (list, title) in goals)
            {
                var (current, entry) = EntryIn(track, list, title);
                if (track.Status.FindProgress(current, entry) is { Place: GoalPlace.Later } state) PutState(p, state with { Place = GoalPlace.Working, OddPlace = null });
            }
        }));
        return new Started(changes);
    }

    /// <summary>Puts an entry in Later.</summary>
    public void PutInLater(GoalListDefinition list, string title)
    {
        var track = Read();
        var (current, entry) = EntryIn(track, list, title);
        if (track.Status.IsFinished(current, entry)) return;   // finished stays finished
        PutState(playthrough, (track.Status.FindProgress(current, entry) ?? new GoalProgress(current.File, entry.Title, GoalPlace.Working)) with { Place = GoalPlace.Later, OddPlace = null });
    }

    /// <summary>Gives progress that matched no entry to one that's in the list, with the parts it had.</summary>
    public void Reattach(GoalListDefinition list, GoalProgress leftover, string title) => Whole(() =>
    {
        var parts = PartsOf(ListFiles.LoadProgress(game, playthrough), leftover.List, leftover.Title);
        EditProgress(playthrough, p =>
        {
            RemoveState(p, leftover.List, leftover.Title);
            PutState(p, leftover with { List = list.File, Title = title });
        });
        foreach (var part in parts) MoveHave([playthrough], part, part with { List = list.File, Goal = title });
    });

    /// <summary>Gives something had that nothing needs to another need.</summary>
    public void ReattachHave(ItemKey have, ItemKey need) => MoveHave([playthrough], have, need);

    /// <summary>Drops progress that matches no entry.</summary>
    public void Forget(GoalProgress leftover) => ForgetEntry(playthrough, leftover.List, leftover.Title);

    private void ForgetEntry(string user, string list, string title)
    {
        var progress = ListFiles.LoadProgress(game, user);
        var parts = PartsOf(progress, list, title);
        if (parts.Count == 0 && !progress.Entries.Any(e => Matches(e, list, title))) return;
        EditProgress(user, p =>
        {
            RemoveState(p, list, title);
            foreach (var part in parts) PutHave(p, part, 0, null);
        });
    }

    private static bool Matches(GoalProgress e, string list, string title) =>
        string.Equals(e.List, list, StringComparison.OrdinalIgnoreCase) && Names.Same(e.Title, title);

    // ---- playthroughs ----

    /// <summary>Adds a playthrough and returns its folder. Shared lists are there already; copyOwn also brings over this one's own.</summary>
    public string CreatePlaythrough(string name, bool copyOwn)
    {
        Require(name, "A playthrough needs a name.");
        RequireGame();
        // Once there's a second one, the first has to exist as a folder to still be listed.
        if (!File.Exists(ListFiles.ProgressPath(game, playthrough)))
            EditProgress(playthrough, p => p.Set(["name"], ListFiles.LoadProgress(game, playthrough).Name));
        var folder = Slug.Unique(name, f => Directory.Exists(ListFiles.PlaythroughPath(game, f)));
        EditProgress(folder, p => p.Set(["name"], name.Trim()));
        var own = ListFiles.OwnLists(game, playthrough);
        if (copyOwn && Directory.Exists(own))
        {
            Directory.CreateDirectory(ListFiles.OwnLists(game, folder));
            foreach (var file in Directory.EnumerateFiles(own, "*" + ListFiles.Extension))
                File.Copy(file, System.IO.Path.Combine(ListFiles.OwnLists(game, folder), System.IO.Path.GetFileName(file)));
        }
        return folder;
    }

    public void RenamePlaythrough(string folder, string name)
    {
        Require(name, "A playthrough needs a name.");
        EditProgress(folder, p => p.Set(["name"], name.Trim()));
    }

    public void DeletePlaythrough(string folder)
    {
        if (ListFiles.Playthroughs(game).Count < 2) throw new ArgumentException("A game keeps at least one playthrough.");
        recycleBin.DeleteFolder(ListFiles.PlaythroughPath(game, folder));
    }

    // ---- helpers ----

    /// <summary>For changes that reach a list and what playthroughs have: all of it, or nothing.</summary>
    private T Whole<T>(Func<T> change)
    {
        var result = default(T)!;
        GameFiles.Change(game, () => { result = change(); });
        return result;
    }

    private void Whole(Action change) => GameFiles.Change(game, change);

    private static readonly Progress NoProgress = new("", new Dictionary<string, int>(), [], []);

    /// <summary>The playthroughs a list counts in: all that don't have their own version of a shared one, or just this one.</summary>
    private List<string> UsersOf(GoalListDefinition list) => !list.Shared ? [playthrough]
        : ListFiles.Playthroughs(game).Select(p => p.Folder)
            .Where(f => !File.Exists(System.IO.Path.Combine(ListFiles.OwnLists(game, f), list.File + ListFiles.Extension))).ToList();

    private static void Edit(GoalListDefinition list, Action<YamlPatcher> edit)
    {
        if (!File.Exists(list.Path)) throw new GameChangedException();
        YamlFile.Edit(list.Path, edit);
    }

    private void EditProgress(string user, Action<YamlPatcher> edit)
    {
        RequireGame();
        YamlFile.Edit(ListFiles.ProgressPath(game, user), edit);
    }

    /// <summary>Checked before a change that spans files, so it doesn't stop halfway or leave out what it couldn't read.</summary>
    private void RequireReadable(IEnumerable<string> users)
    {
        foreach (var user in users)
            if (ListFiles.LoadProgress(game, user) is { Readable: false } progress)
                throw new IOException($"Playthrough \"{progress.Name}\": {progress.Problems[0]} Fix that first; nothing was changed.");
    }

    /// <summary>Writing into a folder that was renamed or deleted elsewhere would bring it back.</summary>
    private void RequireGame()
    {
        if (!Directory.Exists(game)) throw new DirectoryNotFoundException("The game's folder no longer exists; nothing was changed.");
    }

    private static void Require(string text, string message)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException(message);
    }

    private static void RequireAmount(int? amount)
    {
        if (amount < 1) throw new ArgumentException("An amount has to be 1 or more.");
    }

    private static int CountAt(YamlPatcher p, IReadOnlyList<object> path) => p.Node(path) is { Kind: YamlNodeKind.Sequence } list ? list.Items.Count : 0;
    private static int Count(YamlPatcher p, string key) => CountAt(p, [key]);

    private static string? Value(YamlPatcher p, params object[] path) => p.Node(path) is { Kind: YamlNodeKind.Scalar } v ? v.Value : null;

    private static int Find(YamlPatcher p, IReadOnlyList<object> list, string key, string value)
    {
        for (var i = 0; i < CountAt(p, list); i++)
            if (Value(p, [.. list, i, key]) is { } v && Names.Same(v, value)) return i;
        return -1;
    }

    private static bool IsFor(YamlPatcher p, int i, string list, string? title = null) =>
        string.Equals(Value(p, "entries", i, "list"), list, StringComparison.OrdinalIgnoreCase)
        && (title is null || Value(p, "entries", i, "title") is { } t && Names.Same(t, title));

    private static int Entry(YamlPatcher p, string title) => Find(p, ["entries"], "title", title) is var i and >= 0 ? i : throw new GameChangedException();

    /// <summary>A need is a mapping, or just a name.</summary>
    private static string NeedName(YamlPatcher p, int entry, int need) =>
        p.Node(["entries", entry, "needs", need]) is { Kind: YamlNodeKind.Scalar } plain ? plain.Value ?? "" : Value(p, "entries", entry, "needs", need, "name") ?? "";

    private static int NeedIndex(YamlPatcher p, int entry, string name)
    {
        for (var i = 0; i < CountAt(p, ["entries", entry, "needs"]); i++)
            if (Names.Same(NeedName(p, entry, i), name)) return i;
        return -1;
    }

    private static object[] NeedPath(YamlPatcher p, string title, string need)
    {
        var entry = Entry(p, title);
        return NeedIndex(p, entry, need) is var i and >= 0 ? MappingNeed(p, entry, i) : throw new GameChangedException();
    }

    /// <summary>The path to a need, first turning one that's just a name into a mapping that can hold more.</summary>
    private static object[] MappingNeed(YamlPatcher p, int entry, int need)
    {
        object[] path = ["entries", entry, "needs", need];
        if (p.Node(path) is { Kind: YamlNodeKind.Scalar }) p.NameItem(path, "name");
        return path;
    }

    private static object[] Owner(YamlPatcher p, string title, string? need) => need is null ? ["entries", Entry(p, title)] : NeedPath(p, title, need);

    private static (string? Title, string? Url) LinkAt(YamlPatcher p, IReadOnlyList<object> links, int i) =>
        (Value(p, [.. links, i, "title"]), (Value(p, [.. links, i, "url"]) ?? Value(p, [.. links, i]))?.Trim());

    /// <summary>A link's place: the same title and address if there is one, else the same address.</summary>
    private static int LinkIndex(YamlPatcher p, IReadOnlyList<object> links, ListLink link)
    {
        var all = Enumerable.Range(0, CountAt(p, links)).Select(i => LinkAt(p, links, i)).ToList();
        var exact = all.FindIndex(l => l.Url == link.Url && l.Title == link.Title);
        return exact >= 0 ? exact : all.FindIndex(l => l.Url == link.Url);
    }

    private static KeyValuePair<string, object?>[] LinkItem(ListLink link) =>
        [new("title", string.IsNullOrWhiteSpace(link.Title) ? null : Names.Clean(link.Title)), new("url", link.Url)];
}
