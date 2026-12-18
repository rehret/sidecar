using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Notes;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Lists;

/// <summary>
/// Every change to a game's lists, progress and playthroughs. Items are found by name in the file
/// as it is at that moment, so an edit made elsewhere is never written over at a stale position.
/// Changes that touch a list and its progress write the new name to the progress first and take the
/// old one out last, so a failure in between never loses a tick.
/// </summary>
/// <param name="today">The day to write on what changes; the computer's own when not given.</param>
public sealed class ListEditor(string game, string playthrough, IRecycleBin? recycleBin = null, DateOnly? today = null)
{
    private DateOnly Today => today ?? DateOnly.FromDateTime(DateTime.Now);

    private readonly IRecycleBin recycleBin = recycleBin ?? new WindowsRecycleBin();

    // ---- lists ----

    /// <summary>Creates a list and returns its file name. Never one that old progress still refers to.</summary>
    public string CreateList(string name, bool shared, IReadOnlyList<string>? stages = null)
    {
        Require(name, "A list needs a name.");
        RequireGame();
        var file = Slug.Unique(name, Taken);
        YamlFile.Edit(System.IO.Path.Combine(shared ? ListFiles.SharedLists(game) : ListFiles.OwnLists(game, playthrough), file + ListFiles.Extension), p =>
        {
            p.Set(["name"], name.Trim());
            if (stages is { Count: > 0 }) p.Set(["stages"], stages);
        });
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

    public void RenameList(GameList list, string name)
    {
        Require(name, "A list needs a name.");
        Edit(list, p => p.Set(["name"], name.Trim()));
    }

    /// <summary>To the Recycle Bin. Progress stays, so restoring the file brings everything back.</summary>
    public void DeleteList(GameList list) => recycleBin.Delete(list.Path);

    /// <summary>Gives this playthrough its own copy of a shared list, which takes the shared one's place here.</summary>
    public void MakeOwn(GameList list)
    {
        var target = System.IO.Path.Combine(ListFiles.OwnLists(game, playthrough), list.File + ListFiles.Extension);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        File.Copy(list.Path, target);
    }

    /// <summary>Makes this playthrough's own list one that every playthrough uses.</summary>
    public void MakeShared(GameList list)
    {
        var target = System.IO.Path.Combine(ListFiles.SharedLists(game), list.File + ListFiles.Extension);
        if (File.Exists(target))
            throw new IOException($"The other playthroughs already have a shared \"{ListFiles.LoadList(target, true).Name}\" that this list replaces here. Delete this one to go back to it.");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        File.Move(list.Path, target);
    }

    /// <summary>
    /// Sets the stages; none turns the list into plain ticks. When as many stages come back as there
    /// were, one that differs in place was renamed, and entries in it follow. Finished entries stay
    /// finished when the stages go.
    /// </summary>
    public void SetStages(GameList list, IReadOnlyList<string> stages)
    {
        var wanted = stages.Select(s => s.Trim()).Where(s => s.Length > 0).DistinctBy(Names.Key).ToList();
        if (wanted.Count == 1) throw new ArgumentException("A list needs at least two stages, or none for plain ticks.");
        var renamed = wanted.Count != list.Stages.Count ? []
            : list.Stages.Zip(wanted).Where(z => !Names.Same(z.First, z.Second)
                && !wanted.Any(w => Names.Same(w, z.First)) && !list.Stages.Any(s => Names.Same(s, z.Second))).ToList();
        if (renamed.Count > 0 || wanted.Count == 0) RequireReadable(UsersOf(list));
        if (wanted.Count == 0 && list.Stages.Count > 0)
            foreach (var user in UsersOf(list))
                foreach (var entry in ListFiles.LoadProgress(game, user).Entries.Where(e => string.Equals(e.List, list.File, StringComparison.OrdinalIgnoreCase) && e.Stage is not null && Names.Same(e.Stage, list.Stages[^1])).ToList())
                    SetState(user, list.File, entry.Title, null, done: true, entry.Date);
        Edit(list, p => { if (wanted.Count == 0) p.Remove(["stages"]); else p.Set(["stages"], wanted); });
        foreach (var (from, to) in renamed)
            foreach (var other in UsersOf(list))
                EditProgress(other, p =>
                {
                    for (var i = 0; i < Count(p, "entries"); i++)
                        if (IsFor(p, i, list.File) && Value(p, "entries", i, "stage") is { } stage && Names.Same(stage, from)) p.Set(["entries", i, "stage"], to);
                });
    }

    // ---- entries ----

    /// <summary>Adds an entry, with " 2", " 3"... when the title is taken. Returns the title it got.</summary>
    public string AddEntry(GameList list, string title, ListLink? link = null)
    {
        Require(title, "An entry needs a title.");
        title = Names.Clean(title);
        var unique = title;
        Edit(list, p =>
        {
            for (var n = 2; Find(p, ["entries"], "title", unique) >= 0; n++) unique = $"{title} {n}";
            p.Append(["entries"], [new("title", unique)]);
            if (link is not null) p.Append(["entries", Count(p, "entries") - 1, "links"], LinkItem(link));
        });
        return unique;
    }

    public void RenameEntry(GameList list, string title, string newTitle)
    {
        Require(newTitle, "An entry needs a title.");
        newTitle = newTitle.Trim();
        var users = Names.Same(title, newTitle) ? [] : UsersOf(list);
        RequireReadable(users);
        if (users.Count > 0 && list.Entries.Any(e => Names.Same(e.Title, newTitle))) throw new ArgumentException($"There's already an entry called \"{newTitle}\".");
        foreach (var user in users)
            if (ListFiles.LoadProgress(game, user).Entries.FirstOrDefault(e => Matches(e, list.File, title)) is { } old)
                SetState(user, list.File, newTitle, old.Stage, old.Done, old.Date);
        Edit(list, p => p.Set(["entries", Entry(p, title), "title"], newTitle));
        foreach (var user in users) ForgetEntry(user, list.File, title);
    }

    /// <summary>Takes the entry out, along with where it stood. What the player holds stays.</summary>
    public void RemoveEntry(GameList list, string title)
    {
        var users = UsersOf(list);
        RequireReadable(users);
        Edit(list, p => p.Remove(["entries", Entry(p, title)]));
        foreach (var user in users) ForgetEntry(user, list.File, title);
    }

    public void MoveEntry(GameList list, string title, int by) => Edit(list, p =>
    {
        var from = Entry(p, title);
        var to = Math.Clamp(from + by, 0, Count(p, "entries") - 1);
        if (to != from) p.Move(["entries"], from, to);
    });

    public void SetNotes(GameList list, string title, string notes) => Edit(list, p =>
    {
        object[] path = ["entries", Entry(p, title), "notes"];
        if (string.IsNullOrWhiteSpace(notes)) p.Remove(path);
        else p.Set(path, notes.Trim().Replace("\r\n", "\n"));
    });

    /// <summary>Adds a link to an entry, or to one of its needs. The same address isn't added twice.</summary>
    public void AddLink(GameList list, string title, string? need, ListLink link)
    {
        if (!GameLibrary.IsWebUrl(link.Url)) throw new ArgumentException("A link has to start with http:// or https://.");
        Edit(list, p =>
        {
            var path = Owner(p, title, need).Append("links").ToList();
            if (LinkIndex(p, path, link) < 0) p.Append(path, LinkItem(link));
        });
    }

    public void RemoveLink(GameList list, string title, string? need, ListLink link) => Edit(list, p =>
    {
        var path = Owner(p, title, need).Append("links").ToList();
        if (LinkIndex(p, path, link) is var i and >= 0) p.Remove([.. path, i]);
    });

    /// <summary>Gives a link another title or address, where it is.</summary>
    public void UpdateLink(GameList list, string title, string? need, ListLink link, ListLink changed)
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

    public void MoveLink(GameList list, string title, string? need, ListLink link, int by) => Edit(list, p =>
    {
        var links = Owner(p, title, need).Append("links").ToList();
        var from = LinkIndex(p, links, link);
        if (from < 0) throw new GameChangedException();
        var to = Math.Clamp(from + by, 0, CountAt(p, links) - 1);
        if (to != from) p.Move(links, from, to);
    });

    // ---- needs ----

    /// <summary>Adds a need. Its kind is the one the name already has in this game, if any.</summary>
    public void AddNeed(GameList list, string title, string name, int? amount, bool usedUp)
    {
        Require(name, "A need has to have a name.");
        RequireAmount(amount);
        usedUp = KindOf(name) ?? usedUp;
        Edit(list, p =>
        {
            var entry = Entry(p, title);
            if (NeedIndex(p, entry, name) >= 0) throw new ArgumentException($"\"{title}\" already needs \"{name.Trim()}\". Change its amount instead.");
            p.Append(["entries", entry, "needs"], [new("name", name.Trim()), new("amount", amount), new("usedUp", usedUp ? true : null)]);
        });
    }

    private bool? KindOf(string name) => new Tracker(ListFiles.AllLists(game), NoProgress).IsUsedUp(name);

    public void SetAmount(GameList list, string title, string need, int? amount)
    {
        RequireAmount(amount);
        Edit(list, p =>
        {
            object[] path = [.. NeedPath(p, title, need), "amount"];
            if (amount is null) p.Remove(path); else p.Set(path, amount.Value);
        });
    }

    public void MoveNeed(GameList list, string title, string need, int by) => Edit(list, p =>
    {
        var entry = Entry(p, title);
        var from = NeedIndex(p, entry, need);
        if (from < 0) throw new GameChangedException();
        object[] needs = ["entries", entry, "needs"];
        var to = Math.Clamp(from + by, 0, CountAt(p, needs) - 1);
        if (to != from) p.Move(needs, from, to);
    });

    public void RemoveNeed(GameList list, string title, string need) => Edit(list, p => p.Remove(NeedPath(p, title, need)));

    /// <summary>Changes whether something is used up, everywhere it's needed. One name is one thing across the game.</summary>
    public void SetUsedUp(string name, bool usedUp) => EveryNeed(name, (p, path) =>
    {
        if (usedUp) p.Set([.. path, "usedUp"], true); else p.Remove([.. path, "usedUp"]);
    });

    /// <summary>Renames something in every list of the game, and in what each playthrough has. Returns how many entries changed.</summary>
    public int RenameNeed(string name, string newName)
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
            if (progress.Have.TryGetValue(Names.Key(name), out var amount))
                SetHave(user, newName, Math.Max(amount, progress.Have.GetValueOrDefault(Names.Key(newName))), Day.Later(progress.DateOf(name), progress.DateOf(newName)));
        }
        var changed = EveryNeed(name, (p, path) => p.Set([.. path, "name"], newName));
        foreach (var user in users.Where(u => ListFiles.LoadProgress(game, u).Have.ContainsKey(Names.Key(name)))) SetHave(user, name, 0, null);
        return changed;
    }

    /// <summary>Renames a need in one entry only, which makes it another thing: the new name's kind applies, and what's had stays with the old name.</summary>
    public void RenameNeedHere(GameList list, string title, string name, string newName)
    {
        Require(newName, "A need has to have a name.");
        newName = newName.Trim();
        var kind = KindOf(newName);
        Edit(list, p =>
        {
            if (!Names.Same(name, newName) && NeedIndex(p, Entry(p, title), newName) >= 0) throw new ArgumentException($"\"{title}\" already needs \"{newName}\".");
            var path = NeedPath(p, title, name);
            p.Set([.. path, "name"], newName);
            if (kind == true) p.Set([.. path, "usedUp"], true);
            else if (kind == false) p.Remove([.. path, "usedUp"]);
        });
    }

    /// <summary>
    /// Turns entries into needs of one goal in the same list: a new entry where the first of them was, or
    /// one that's there. Links come along, notes go to the goal's, and a finished entry becomes
    /// something that's had, in each playthrough.
    /// </summary>
    public Grouped Group(GameList list, IReadOnlyList<string> titles, string goal)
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
        var users = UsersOf(now);
        RequireReadable(users);
        var kinds = moving.ToDictionary(e => e, e => KindOf(e.Title));
        var paths = users.Select(u => ListFiles.ProgressPath(game, u)).Where(File.Exists).Append(list.Path).ToList();
        var before = paths.Select(File.ReadAllBytes).ToList();

        // What's had goes in first and the entries' own progress comes out last, so a failure in between loses nothing.
        foreach (var user in users)
        {
            var track = new Tracker([now], ListFiles.LoadProgress(game, user));
            foreach (var entry in moving.Where(e => track.IsFinished(now, e)))
                SetHave(user, entry.Title, Math.Max(1, track.Have(entry.Title)), Day.Later(track.State.DateOf(entry.Title), track.ProgressOf(now, entry)?.Date));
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
            foreach (var entry in moving) p.Remove(["entries", Entry(p, entry.Title)]);
        });
        foreach (var user in users) foreach (var entry in moving) ForgetEntry(user, list.File, entry.Title);
        return new Grouped(goal, paths.Select((path, i) => (path, before[i], File.ReadAllBytes(path))).ToList());
    }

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

    private static bool Needs(GameList list, string name) => list.Entries.Any(e => e.Needs.Any(n => Names.Same(n.Name, name)));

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
                        if (!Names.Same(NeedName(p, e, n), name)) continue;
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
    public void SetHave(string name, int amount)
    {
        var before = ListFiles.LoadProgress(game, playthrough);
        SetHave(name, amount, amount > before.Have.GetValueOrDefault(Names.Key(name)) ? Today : before.DateOf(name));
    }

    /// <summary>Sets how many are had, and the day that was, to put back what was there.</summary>
    public void SetHave(string name, int amount, DateOnly? date) => SetHave(playthrough, name, amount, date);

    private void SetHave(string user, string name, int amount, DateOnly? date) => EditProgress(user, p => PutHave(p, name, amount, date));

    private static void PutHave(YamlPatcher p, string name, int amount, DateOnly? date)
    {
        var count = Count(p, "have");
        var found = -1;
        for (var i = count - 1; i >= 0; i--)
        {
            if (p.Node(["have", i]) is not { } node || !Names.Same(node.Kind == YamlNodeKind.Scalar ? node.Value ?? "" : Value(p, "have", i, "name") ?? "", name)) continue;
            // One line per name: a repeat, a plain name, or something no longer had comes out.
            if (found >= 0 || amount <= 0 || node.Kind == YamlNodeKind.Scalar) p.Remove(["have", i]);
            else found = i;
        }
        if (amount <= 0) return;
        if (found < 0) p.Append(["have"], [new("name", name.Trim()), new("amount", amount == 1 ? null : amount), new("date", date is { } day ? Day.Text(day) : null)]);
        else
        {
            if (amount > 1) p.Set(["have", FindHave(p, name), "amount"], amount);
            else p.Remove(["have", FindHave(p, name), "amount"]);
            PutDate(p, ["have", FindHave(p, name), "date"], date);
        }
    }

    private static void PutDate(YamlPatcher p, object[] path, DateOnly? date)
    {
        if (date is { } day) p.Set(path, Day.Text(day));
        else if (p.Node(path) is not null) p.Remove(path);
    }

    private static int FindHave(YamlPatcher p, string name) => Find(p, ["have"], "name", name);

    /// <summary>Records where an entry stands. The first stage, not done, is what nothing recorded means.</summary>
    public void SetState(GameList list, string title, string? stage, bool done)
    {
        var before = ListFiles.LoadProgress(game, playthrough).Entries.LastOrDefault(e => Matches(e, list.File, title));
        var same = before is not null && before.Done == done && (before.Stage is null ? stage is null : stage is not null && Names.Same(before.Stage, stage));
        SetState(playthrough, list.File, title, stage, done, same ? before!.Date : Today);
    }

    private void SetState(string user, string list, string title, string? stage, bool done, DateOnly? date) =>
        EditProgress(user, p => PutState(p, list, title, stage, done, date));

    private static void PutState(YamlPatcher p, string list, string title, string? stage, bool done, DateOnly? date)
    {
        var keep = stage is not null || done;
        var found = -1;
        for (var i = Count(p, "entries") - 1; i >= 0; i--)
        {
            if (!IsFor(p, i, list, title)) continue;
            if (found >= 0) p.Remove(["entries", found]);   // the later of two, which is the one that counted
            found = i;
        }
        if (found >= 0 && !keep) p.Remove(["entries", found]);
        else if (found >= 0)
        {
            // In place, so a comment on it stays.
            if (stage is null) p.Remove(["entries", found, "stage"]); else p.Set(["entries", found, "stage"], stage);
            if (done) p.Set(["entries", found, "done"], true); else p.Remove(["entries", found, "done"]);
            PutDate(p, ["entries", found, "date"], date);
        }
        else if (keep) p.Append(["entries"], [new("list", list), new("title", title.Trim()), new("stage", stage), new("done", done ? true : null), new("date", date is { } day ? Day.Text(day) : null)]);
    }

    /// <summary>Puts an entry in the last stage, or ticks it, and takes what it uses up off what's had. One write, so it's all or nothing.</summary>
    public Finished Finish(GameList list, string title)
    {
        var track = new Tracker(ListFiles.Lists(game, playthrough), ListFiles.LoadProgress(game, playthrough));
        var current = track.Lists.FirstOrDefault(l => string.Equals(l.Path, list.Path, StringComparison.OrdinalIgnoreCase));
        if (current?.Entries.FirstOrDefault(e => Names.Same(e.Title, title)) is not { } entry) throw new GameChangedException();
        var spent = track.IsFinished(current, entry) ? []
            : track.OwnNeeds(entry).Where(n => track.IsUsedUp(n.Name) == true)
                .Select(n => (n.Name, Amount: Math.Min(n.Count, track.Have(n.Name)), Date: track.State.DateOf(n.Name))).Where(n => n.Amount > 0).ToList();
        var before = track.ProgressOf(current, entry);
        var date = track.IsFinished(current, entry) ? before?.Date : Today;
        EditProgress(playthrough, p =>
        {
            foreach (var (name, amount, got) in spent) PutHave(p, name, track.Have(name) - amount, got);
            PutState(p, list.File, entry.Title, current.Stages.LastOrDefault(), done: current.Stages.Count == 0, date);
        });
        return new Finished(current, entry.Title, spent, before);
    }

    /// <summary>Gives back what finishing took. What was had or spent since still counts.</summary>
    public void Undo(Finished finished)
    {
        var now = ListFiles.LoadProgress(game, playthrough);
        EditProgress(playthrough, p =>
        {
            foreach (var (name, amount, date) in finished.Spent)
                PutHave(p, name, (int)Math.Min(int.MaxValue, (long)now.Have.GetValueOrDefault(Names.Key(name)) + amount), Day.Later(date, now.DateOf(name)));
            PutState(p, finished.List.File, finished.Title, finished.Before?.Stage, finished.Before?.Done ?? false, finished.Before?.Date);
        });
    }

    /// <summary>Gives progress that matched no entry to one that's in the list.</summary>
    public void Reattach(GameList list, EntryProgress leftover, string title) => EditProgress(playthrough, p =>
    {
        PutState(p, leftover.List, leftover.Title, null, false, null);
        PutState(p, list.File, title, leftover.Stage, leftover.Done, leftover.Date);
    });

    /// <summary>Gives something had that nothing needs to a need under another name.</summary>
    public void ReattachHave(string name, string need)
    {
        var now = ListFiles.LoadProgress(game, playthrough);
        EditProgress(playthrough, p =>
        {
            PutHave(p, name, 0, null);
            PutHave(p, need, Math.Max(now.Have.GetValueOrDefault(Names.Key(name)), now.Have.GetValueOrDefault(Names.Key(need))), Day.Later(now.DateOf(name), now.DateOf(need)));
        });
    }

    /// <summary>Drops progress that matches no entry.</summary>
    public void Forget(EntryProgress leftover) => ForgetEntry(playthrough, leftover.List, leftover.Title);

    private void ForgetEntry(string user, string list, string title)
    {
        if (ListFiles.LoadProgress(game, user).Entries.Any(e => Matches(e, list, title))) SetState(user, list, title, null, false, null);
    }

    private static bool Matches(EntryProgress e, string list, string title) =>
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

    private static readonly Progress NoProgress = new("", new Dictionary<string, int>(), [], []);

    /// <summary>The playthroughs a list counts in: all that don't have their own version of a shared one, or just this one.</summary>
    private List<string> UsersOf(GameList list) => !list.Shared ? [playthrough]
        : ListFiles.Playthroughs(game).Select(p => p.Folder)
            .Where(f => !File.Exists(System.IO.Path.Combine(ListFiles.OwnLists(game, f), list.File + ListFiles.Extension))).ToList();

    private static void Edit(GameList list, Action<YamlPatcher> edit)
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
