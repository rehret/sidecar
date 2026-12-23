using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Lists.Tracking;
using Sidecar.Core.Notes;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Lists;

/// <summary>
/// Every change to a game's lists: the lists themselves, their goals, needs and links. A change that a goal's
/// progress has to follow, such as a rename, changes it in every playthrough that uses the list, whole or not at all.
/// </summary>
/// <param name="today">The day to write on what changes; the computer's own when not given.</param>
public sealed class ListEditor(string game, string playthrough, IRecycleBin? recycleBin = null, DateOnly? today = null)
{
    private DateOnly Today => today ?? DateOnly.FromDateTime(DateTime.Now);

    private readonly IRecycleBin recycleBin = recycleBin ?? new WindowsRecycleBin();

    private static readonly Progress NoProgress = new("", new Dictionary<string, int>(), [], []);

    // ---- lists ----

    /// <summary>Creates a list and returns its file name. Never one that old progress still refers to.</summary>
    public string CreateList(string name, bool shared)
    {
        RequireText(name, "A list needs a name.");
        if (!Directory.Exists(game))
            throw new DirectoryNotFoundException("The game's folder no longer exists; nothing was changed.");
        var file = Slug.Unique(name, IsTaken);
        var folder = shared ? ListFiles.SharedLists(game) : ListFiles.OwnLists(game, playthrough);
        GoalListFile.Create(System.IO.Path.Combine(folder, file + ListFiles.Extension), name.Trim());
        return file;
    }

    private bool IsTaken(string file)
    {
        if (File.Exists(System.IO.Path.Combine(ListFiles.SharedLists(game), file + ListFiles.Extension))) return true;
        return ListFiles.Playthroughs(game).Any(other =>
            File.Exists(System.IO.Path.Combine(ListFiles.OwnLists(game, other.Folder), file + ListFiles.Extension)) ||
            IsMentionedInProgress(other.Folder, file));
    }

    private bool IsMentionedInProgress(string folder, string file)
    {
        var progress = ListFiles.LoadProgress(game, folder);
        if (progress.Readable)
            return progress.Entries.Any(record => string.Equals(record.List, file, StringComparison.OrdinalIgnoreCase));
        // What can't be read may still mention it.
        return File.ReadAllText(ListFiles.ProgressPath(game, folder))
            .Contains(file, StringComparison.OrdinalIgnoreCase);
    }

    public void RenameList(GoalListDefinition list, string name)
    {
        RequireText(name, "A list needs a name.");
        GoalListFile.Edit(list, file => file.SetName(name.Trim()));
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
            throw new IOException(
                $"The other playthroughs already have a shared \"{ListFiles.LoadList(target, true).Name}\" that this list replaces here. Delete this one to go back to it.");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        File.Move(list.Path, target);
    }

    // ---- goals ----

    /// <summary>Adds a goal, with " 2", " 3"... when the title is taken. Returns the title it got.</summary>
    public string AddGoal(GoalListDefinition list,
        string title,
        ListLink? link = null,
        string? card = null,
        string? lookup = null) => ChangeAllOrNothing(() =>
    {
        RequireText(title, "An entry needs a title.");
        var cleaned = Names.Clean(title);
        var added = cleaned;
        GoalListFile.Edit(list, file =>
        {
            added = file.FindFreeTitle(cleaned);
            var lookupName = string.IsNullOrWhiteSpace(lookup) || Names.Same(lookup, added)
                ? null
                : Names.Clean(lookup);
            file.AddGoal(added, card, lookupName, link);
        });
        // A record left from an earlier goal with this title is taken over, as it always was.
        var progress = EditProgress(playthrough);
        if (!progress.HasRecord(list.File, added))
            progress.PutRecord(new GoalProgress(list.File, added, GoalPlace.Working, Today));
        return added;
    });

    public void RenameGoal(GoalListDefinition list, string title, string newTitle) => ChangeAllOrNothing(() =>
    {
        RequireText(newTitle, "An entry needs a title.");
        newTitle = newTitle.Trim();
        var playthroughs = Names.Same(title, newTitle) ? [] : FindPlaythroughsUsing(list);
        RequireReadable(playthroughs);
        if (playthroughs.Count > 0 && list.Goals.Any(goal => Names.Same(goal.Title, newTitle)))
            throw new ArgumentException($"There's already an entry called \"{newTitle}\".");
        foreach (var progress in playthroughs) progress.CopyGoal(list.File, title, list.File, newTitle);
        GoalListFile.Edit(list, file => file.RenameGoal(title, newTitle));
        foreach (var progress in playthroughs) progress.ForgetGoal(list.File, title);
    });

    /// <summary>
    /// Takes the goal out, along with where it stood and its parts. What else the player holds stays.
    /// </summary>
    public void RemoveGoal(GoalListDefinition list, string title) => ChangeAllOrNothing(() =>
    {
        var playthroughs = FindPlaythroughsUsing(list);
        RequireReadable(playthroughs);
        GoalListFile.Edit(list, file => file.RemoveGoal(title));
        foreach (var progress in playthroughs) progress.ForgetGoal(list.File, title);
    });

    /// <summary>Moves a goal to the end of another list, as it's written, with where it stands in every playthrough.</summary>
    public void MoveGoalTo(GoalListDefinition list, string title, GoalListDefinition to) => ChangeAllOrNothing(() =>
    {
        if (string.Equals(list.Path, to.Path, StringComparison.OrdinalIgnoreCase)) return;
        if (!File.Exists(list.Path) || !File.Exists(to.Path)) throw new GameChangedException();
        list = ListFiles.LoadList(list.Path, list.Shared);
        to = ListFiles.LoadList(to.Path, to.Shared);
        if (new[] { list, to }.FirstOrDefault(candidate => !candidate.Readable) is { } broken)
            throw new IOException($"{broken.Problems[0]} Fix that first; nothing was changed.");
        var goal = list.Goals.FirstOrDefault(candidate => Names.Same(candidate.Title, title)) ??
                   throw new GameChangedException();
        if (to.Goals.Any(candidate => Names.Same(candidate.Title, title)))
            throw new ArgumentException($"\"{to.Name}\" already has an entry called \"{goal.Title}\".");
        var isIncluded = list.Goals.Any(candidate => candidate.Includes.Any(included => Names.Same(included, title)));
        if (goal.Includes.Count > 0 || isIncluded)
            throw new ArgumentException(
                $"\"{goal.Title}\" is together with another goal in \"{list.Name}\", and goals only include others in their own list. Take it out of what's included first, or give both a card in Reference.");
        var from = FindPlaythroughsUsing(list);
        var there = FindPlaythroughsUsing(to);
        var thereFolders = FindFoldersUsing(to);
        if (FindFoldersUsing(list).Any(folder => !thereFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)))
            throw new ArgumentException(
                $"Not every playthrough that uses \"{list.Name}\" uses \"{to.Name}\" too, so the others would lose \"{goal.Title}\".");
        RequireReadable(there);
        (IReadOnlyList<string> Lines, int Indent) taken = default;
        GoalListFile.Edit(list, file => taken = file.TakeGoal(title));
        GoalListFile.Edit(to, file => file.PutGoal(taken));
        // What's left there of an earlier goal with this title isn't about this one.
        foreach (var progress in there) progress.ForgetGoal(to.File, title);
        foreach (var progress in from)
        {
            progress.CopyGoal(list.File, title, to.File, goal.Title);
            progress.ForgetGoal(list.File, title);
        }
    });

    /// <summary>Connects a goal to a card, or with null takes the connection away.</summary>
    public void SetCard(GoalListDefinition list, string title, string? card) =>
        GoalListFile.Edit(list, file => file.SetGoalValue(title, "card", card));

    /// <summary>Sets the name the goal is looked up by. Its own title needs no mention.</summary>
    public void SetLookup(GoalListDefinition list, string title, string? name)
    {
        var lookup = string.IsNullOrWhiteSpace(name) || Names.Same(name, title) ? null : Names.Clean(name);
        GoalListFile.Edit(list, file => file.SetGoalValue(title, "lookup", lookup));
    }

    /// <summary>Makes one goal part of another in the same list.</summary>
    public void Include(GoalListDefinition list, string title, string smaller) =>
        GoalListFile.Edit(list, file => file.Include(title, smaller));

    public void Exclude(GoalListDefinition list, string title, string smaller) =>
        GoalListFile.Edit(list, file => file.Exclude(title, smaller));

    public void MoveGoal(GoalListDefinition list, string title, int by) =>
        GoalListFile.Edit(list, file => file.MoveGoal(title, by));

    public void SetNotes(GoalListDefinition list, string title, string notes) =>
        GoalListFile.Edit(list, file => file.SetNotes(title, notes));

    /// <summary>
    /// Turns goals into needs of one goal in the same list: a new goal where the first of them was, or one that's
    /// there. Links come along, notes go to the goal's, and a finished goal becomes something that's held, in each
    /// playthrough.
    /// </summary>
    public Grouped Group(GoalListDefinition list, IReadOnlyList<string> titles, string goal) => ChangeAllOrNothing(() =>
    {
        RequireText(goal, "The goal needs a name.");
        goal = Names.Clean(goal);
        if (titles.Count == 0) throw new ArgumentException("Pick at least one entry.");
        if (titles.Any(title => Names.Same(title, goal)))
            throw new ArgumentException(
                $"\"{goal}\" can't be its own goal. Leave it out, or give the goal another name.");
        // As the file is now: the goals may have been changed since they were shown.
        var now = ListFiles.LoadList(list.Path, list.Shared);
        if (!now.Readable) throw new IOException($"{now.Problems[0]} Fix that first; nothing was changed.");
        var moving = now.Goals.Where(candidate => titles.Any(title => Names.Same(title, candidate.Title))).ToList();
        if (moving.Count != titles.Count) throw new GameChangedException();
        RefuseUngroupable(moving);
        var playthroughs = FindPlaythroughsUsing(now);
        RequireReadable(playthroughs);
        var existed = now.Goals.Any(candidate => Names.Same(candidate.Title, goal));
        var consumed = moving.ToDictionary(definition => definition, definition => FindConsumed(definition.Title));
        var paths = FindFoldersUsing(now).Select(folder => ListFiles.ProgressPath(game, folder)).Where(File.Exists)
            .Append(list.Path).ToList();
        var before = paths.Select(File.ReadAllBytes).ToList();

        // What's held goes in first and the goals' own progress comes out last, so a failure in between loses nothing.
        foreach (var progress in playthroughs) HoldFinished(progress, now, moving);
        GoalListFile.Edit(now, file => file.Group(goal, moving, consumed));
        foreach (var progress in playthroughs)
        {
            PlaceGroupedGoal(progress, now, moving, goal, existed);
            foreach (var definition in moving) progress.ForgetGoal(list.File, definition.Title);
        }

        return new Grouped(goal,
            paths.Select((path, index) => (path, before[index], File.ReadAllBytes(path))).ToList());
    });

    private static void RefuseUngroupable(IReadOnlyList<GoalDefinition> moving)
    {
        if (moving.FirstOrDefault(definition => definition.Needs.Count > 0) is { } withNeeds)
            throw new ArgumentException($"\"{withNeeds.Title}\" has needs of its own, so it can't become one.");
        if (moving.FirstOrDefault(definition => definition.Card is not null) is { } withCard)
            throw new ArgumentException(
                $"\"{withCard.Title}\" has a card in Reference, so it can't become a need. Include it in the goal instead.");
        if (moving.FirstOrDefault(definition => definition.Includes.Count > 0) is { } bigger)
            throw new ArgumentException($"\"{bigger.Title}\" includes other goals, so it can't become a need.");
    }

    /// <summary>A finished goal that becomes a need is held: at least one, dated when it was finished or got.</summary>
    private static void HoldFinished(ProgressEditor progress,
        GoalListDefinition list,
        IReadOnlyList<GoalDefinition> moving)
    {
        var current = new Playthrough([list], progress.Read()).Lists[0];
        var finished = moving.Select(definition => current.FindGoal(definition.Title)).OfType<Goal>()
            .Where(goal => goal.IsFinished);
        foreach (var goal in finished)
        {
            var title = goal.Definition.Title;
            var held = Math.Max(1, current.Playthrough.GetAmountHeld(title));
            progress.SetHave(title, held, Day.Later(current.Playthrough.Progress.DateOf(title), goal.Progress?.Date));
        }
    }

    /// <summary>
    /// The goal is worked on if any of them was; a new one made only of what's in Later goes there too. A finished one
    /// stays finished.
    /// </summary>
    private void PlaceGroupedGoal(ProgressEditor progress,
        GoalListDefinition list,
        IReadOnlyList<GoalDefinition> moving,
        string goal,
        bool existed)
    {
        var current = new Playthrough([list], progress.Read()).Lists[0];
        var record = current.Playthrough.Progress.Entries.LastOrDefault(candidate =>
            string.Equals(candidate.List, list.File, StringComparison.OrdinalIgnoreCase) &&
            Names.Same(candidate.Title, goal));
        var places = moving.Select(definition => current.FindGoal(definition.Title)?.Place ?? GoalPlace.Working)
            .ToList();
        var anyWorking = places.Contains(GoalPlace.Working);
        var onlyLater = !existed && places.Contains(GoalPlace.Later) && !anyWorking;
        var place = onlyLater ? GoalPlace.Later : GoalPlace.Working;
        if (record is null) progress.PutRecord(new GoalProgress(list.File, goal, place, Today));
        else if (anyWorking && record.Place == GoalPlace.Later)
            progress.PutRecord(record with { Place = GoalPlace.Working });
        else if (place == GoalPlace.Later && record.Place == GoalPlace.Working)
            progress.PutRecord(record with { Place = GoalPlace.Later, OddPlace = null });
    }

    /// <summary>Puts the files back as they were, unless one has changed since.</summary>
    public void Undo(Grouped grouped)
    {
        var changedSince = grouped.Files.Any(file =>
            !File.Exists(file.Path) || !File.ReadAllBytes(file.Path).AsSpan().SequenceEqual(file.After));
        if (changedSince) throw new GameChangedException();
        foreach (var (path, before, _) in grouped.Files.Where(file => !file.Before.AsSpan().SequenceEqual(file.After)))
        {
            var (text, format) = TextFile.Decode(before);
            TextFile.Write(path, text, format);
        }
    }

    // ---- links ----

    /// <summary>Adds a link to a goal, or to one of its needs. The same address isn't added twice.</summary>
    public void AddLink(GoalListDefinition list, string title, string? need, ListLink link)
    {
        RequireWebAddress(link);
        GoalListFile.Edit(list, file => file.AddLink(title, need, link));
    }

    public void RemoveLink(GoalListDefinition list, string title, string? need, ListLink link) =>
        GoalListFile.Edit(list, file => file.RemoveLink(title, need, link));

    /// <summary>Moves a link of a goal, or of one of its needs, to another goal, also one in another list.</summary>
    public void MoveLinkTo(GoalListDefinition list,
        string title,
        string? need,
        ListLink link,
        GoalListDefinition to,
        string target) => ChangeAllOrNothing(() =>
    {
        if (list.Path == to.Path)
        {
            GoalListFile.Edit(list, file => file.MoveLinkTo(title, need, link, target));
            return;
        }

        (IReadOnlyList<string> Lines, int Indent) taken = default;
        GoalListFile.Edit(list, file => taken = file.TakeLink(title, need, link));
        GoalListFile.Edit(to, file => file.PutLink(target, link, taken));
    });

    /// <summary>Gives a link another title or address, where it is.</summary>
    public void UpdateLink(GoalListDefinition list, string title, string? need, ListLink link, ListLink changed)
    {
        RequireWebAddress(changed);
        GoalListFile.Edit(list, file => file.UpdateLink(title, need, link, changed));
    }

    public void MoveLink(GoalListDefinition list, string title, string? need, ListLink link, int by) =>
        GoalListFile.Edit(list, file => file.MoveLink(title, need, link, by));

    // ---- needs ----

    /// <summary>Adds a need. It's used up or not as the name already is in this game, if it is. A part has its own.</summary>
    public void AddNeed(GoalListDefinition list,
        string title,
        string name,
        int? amount,
        bool usedUp,
        bool part = false,
        bool nice = false)
    {
        RequireText(name, "A need has to have a name.");
        RequireAmount(amount);
        if (!part) usedUp = FindConsumed(name) ?? usedUp;
        var need = new Requirement(name, amount, usedUp, []) { GoalSpecific = part, Optional = nice };
        GoalListFile.Edit(list, file =>
        {
            if (file.HasNeed(title, name))
                throw new ArgumentException($"\"{title}\" already needs \"{name.Trim()}\". Change its amount instead.");
            file.AddNeed(title, need);
        });
    }

    public void SetAmount(GoalListDefinition list, string title, string need, int? amount)
    {
        RequireAmount(amount);
        GoalListFile.Edit(list, file => file.SetAmount(title, need, amount));
    }

    public void MoveNeed(GoalListDefinition list, string title, string need, int by) =>
        GoalListFile.Edit(list, file => file.MoveNeed(title, need, by));

    /// <summary>Takes a need out. What's held of it stays, except for a part, which is nothing without its goal.</summary>
    public void RemoveNeed(GoalListDefinition list, string title, string need) => ChangeAllOrNothing(() =>
    {
        var playthroughs = ReadNeed(list, title, need).GoalSpecific ? FindPlaythroughsUsing(list) : [];
        RequireReadable(playthroughs);
        GoalListFile.Edit(list, file => file.RemoveNeed(title, need));
        foreach (var progress in playthroughs) progress.MoveHeld(new ItemKey(need, list.File, title), null);
    });

    /// <summary>Sets whether the goal can be finished without it.</summary>
    public void SetNice(GoalListDefinition list, string title, string need, bool nice) =>
        GoalListFile.Edit(list, file => file.SetNeedFlag(title, need, "nice", nice));

    /// <summary>
    /// Makes a need a part of its goal alone, or one that's shared by name again. What's held goes along, unless
    /// another goal needs the name too: then it was held for that one as well, and stays where it is.
    /// </summary>
    public void SetPart(GoalListDefinition list, string title, string need, bool part) => ChangeAllOrNothing(() =>
    {
        var now = ReadNeed(list, title, need);
        if (now.GoalSpecific == part) return;
        var playthroughs = FindPlaythroughsUsing(list);
        RequireReadable(playthroughs);
        var neededElsewhere = IsSharedNeedElsewhere(list, title, need);
        var consumed = FindConsumed(need);
        GoalListFile.Edit(list, file =>
        {
            file.SetNeedFlag(title, need, "part", part);
            if (consumed is { } usedUp) file.SetNeedFlag(title, need, "usedUp", usedUp);
        });
        var own = new ItemKey(now.Name, list.File, title);
        ItemKey shared = now.Name;
        foreach (var progress in playthroughs)
        {
            if (!part) progress.MoveHeld(own, shared);
            else if (!neededElsewhere) progress.MoveHeld(shared, own);
        }
    });

    /// <summary>Whether a goal other than this one needs the name as a shared need, in any list of the game.</summary>
    private bool IsSharedNeedElsewhere(GoalListDefinition list, string title, string need)
    {
        foreach (var other in ListFiles.AllLists(game))
        {
            var sameList = string.Equals(other.Path, list.Path, StringComparison.OrdinalIgnoreCase);
            var otherGoals = other.Goals.Where(goal => !(sameList && Names.Same(goal.Title, title)));
            if (otherGoals.Any(goal =>
                    goal.Needs.Any(candidate => !candidate.GoalSpecific && Names.Same(candidate.Name, need))))
                return true;
        }

        return false;
    }

    /// <summary>Makes every change between two versions of a need, or none when one of them can't be made.</summary>
    /// <param name="was">What it was when the change was asked for. What's the same in both is left as the file has it now.</param>
    /// <param name="everywhere">A new name is for every goal that needs it, not only this one.</param>
    public void ChangeNeed(GoalListDefinition list,
        string title,
        RequirementChange was,
        RequirementChange to,
        bool everywhere) => ChangeAllOrNothing(() =>
    {
        var name = was.Name;
        // While it's a part, a new name is this goal's alone.
        if (to.GoalSpecific && !was.GoalSpecific) SetPart(list, title, name, true);
        if (to.Name.Trim() != name)
        {
            var renameHere = !everywhere || ReadNeed(list, title, name).GoalSpecific;
            if (renameHere) RenameNeedHere(list, title, name, to.Name);
            else RenameNeed(name, to.Name);
            name = to.Name.Trim();
        }

        if (!to.GoalSpecific && was.GoalSpecific) SetPart(list, title, name, false);
        if (to.Amount != was.Amount) SetAmount(list, title, name, to.Amount);
        if (to.Optional != was.Optional) SetNice(list, title, name, to.Optional);
        if (to.Consumed != was.Consumed) SetUsedUp(list, title, name, to.Consumed);
    });

    /// <summary>Moves a need, with its links, to another goal of the same list.</summary>
    public void MoveNeedTo(GoalListDefinition list, string title, string need, string target) =>
        ChangeAllOrNothing(() =>
        {
            var moving = ReadNeed(list, title, need);
            if (Names.Same(title, target)) return;
            var playthroughs = moving.GoalSpecific ? FindPlaythroughsUsing(list) : [];
            RequireReadable(playthroughs);
            GoalListFile.Edit(list, file =>
            {
                if (file.HasNeed(target, need))
                    throw new ArgumentException($"\"{target}\" already needs \"{moving.Name}\".");
                file.MoveNeedTo(title, need, target);
            });
            foreach (var progress in playthroughs)
                progress.MoveHeld(new ItemKey(moving.Name, list.File, title),
                    new ItemKey(moving.Name, list.File, target));
        });

    /// <summary>Changes whether something is used up, everywhere it's needed. One name is one thing across the game.</summary>
    public void SetUsedUp(string name, bool usedUp) =>
        ChangeEveryListNeeding(name, file => file.SetSharedNeedFlag(name, "usedUp", usedUp));

    /// <summary>The same for one goal's need: a part has a kind of its own.</summary>
    public void SetUsedUp(GoalListDefinition list, string title, string need, bool usedUp)
    {
        if (ReadNeed(list, title, need).GoalSpecific)
            GoalListFile.Edit(list, file => file.SetNeedFlag(title, need, "usedUp", usedUp));
        else SetUsedUp(need, usedUp);
    }

    /// <summary>Renames something in every list of the game, and in what each playthrough has. Returns how many goals changed.</summary>
    public int RenameNeed(string name, string newName) => ChangeAllOrNothing(() =>
    {
        RequireText(newName, "A need has to have a name.");
        newName = newName.Trim();
        var sameKey = Names.Same(name, newName);
        if (!sameKey && FindConsumed(newName) is not null)
            throw new ArgumentException(
                $"Something called \"{newName}\" is already needed in this game. To use that one, add it and remove \"{name}\".");
        var playthroughs =
            sameKey ? [] : ListFiles.Playthroughs(game).Select(folder => EditProgress(folder.Folder)).ToList();
        RequireReadable(playthroughs);
        // A list that can't be read may need it too, and would be left with the old name.
        if (ListFiles.AllLists(game).FirstOrDefault(list => !list.Readable) is { } broken)
            throw new IOException($"{broken.Problems[0]} Fix that first; nothing was changed.");
        foreach (var progress in playthroughs)
        {
            var held = progress.Read();
            // The new name may be held already, left over from something nothing needs.
            if (held.Of(name) is var amount and > 0)
                progress.SetHave(newName, Math.Max(amount, held.Of(newName)),
                    Day.Later(held.DateOf(name), held.DateOf(newName)));
        }

        var changed = ChangeEveryListNeeding(name, file => file.RenameSharedNeed(name, newName));
        foreach (var progress in playthroughs)
        {
            if (progress.Read().Of(name) > 0) progress.SetHave(name, 0, null);
            progress.RenameSpent(name, newName);
        }

        new TermFile(game).Rename(name, newName);
        return changed;
    });

    /// <summary>
    /// Renames a need in one goal only, which makes it another thing: the new name's kind applies, and what's held
    /// stays with the old name. A part stays what it is, with what's held of it.
    /// </summary>
    public void RenameNeedHere(GoalListDefinition list, string title, string name, string newName) =>
        ChangeAllOrNothing(() =>
        {
            RequireText(newName, "A need has to have a name.");
            newName = newName.Trim();
            var part = ReadNeed(list, title, name).GoalSpecific;
            var consumed = part ? null : FindConsumed(newName);
            var playthroughs = FindPlaythroughsUsing(list);
            RequireReadable(playthroughs);
            GoalListFile.Edit(list, file =>
            {
                if (!Names.Same(name, newName) && file.HasNeed(title, newName))
                    throw new ArgumentException($"\"{title}\" already needs \"{newName}\".");
                file.RenameNeed(title, name, newName);
                if (consumed is { } usedUp) file.SetNeedFlag(title, newName, "usedUp", usedUp);
            });
            foreach (var progress in playthroughs)
            {
                if (part)
                    progress.MoveHeld(new ItemKey(name, list.File, title), new ItemKey(newName, list.File, title));
                progress.RenameSpentOn(list.File, title, name, newName);
            }
        });

    /// <summary>Changes every list that needs the name. Returns how many goals changed.</summary>
    private int ChangeEveryListNeeding(string name, Func<GoalListFile, int> change)
    {
        var changed = 0;
        foreach (var list in ListFiles.AllLists(game).Where(list => NeedsShared(list, name)))
            GoalListFile.Edit(list, file => changed += change(file));
        return changed;
    }

    private static bool NeedsShared(GoalListDefinition list, string name) =>
        list.Goals.Any(goal => goal.Needs.Any(need => !need.GoalSpecific && Names.Same(need.Name, name)));

    /// <summary>A need as the file has it now.</summary>
    private static Requirement ReadNeed(GoalListDefinition list, string title, string need)
    {
        if (!File.Exists(list.Path)) throw new GameChangedException();
        var goal = ListFiles.LoadList(list.Path, list.Shared).Goals
            .FirstOrDefault(candidate => Names.Same(candidate.Title, title));
        return goal?.Needs.FirstOrDefault(candidate => Names.Same(candidate.Name, need)) ??
               throw new GameChangedException();
    }

    /// <summary>Whether the name is used up wherever this game needs it, or null when nothing needs it yet.</summary>
    private bool? FindConsumed(string name) => new Playthrough(ListFiles.AllLists(game), NoProgress).IsConsumed(name);

    // ---- playthroughs and checks ----

    /// <summary>The playthroughs a list counts in: all that don't have their own version of a shared one, or just this one.</summary>
    private List<string> FindFoldersUsing(GoalListDefinition list)
    {
        if (!list.Shared) return [playthrough];
        return ListFiles.Playthroughs(game)
            .Select(other => other.Folder)
            .Where(folder =>
                !File.Exists(System.IO.Path.Combine(ListFiles.OwnLists(game, folder), list.File + ListFiles.Extension)))
            .ToList();
    }

    private List<ProgressEditor> FindPlaythroughsUsing(GoalListDefinition list) =>
        FindFoldersUsing(list).Select(EditProgress).ToList();

    private ProgressEditor EditProgress(string folder) => new(game, folder, today);

    /// <summary>For changes that reach a list and what playthroughs have: all of it, or nothing.</summary>
    private T ChangeAllOrNothing<T>(Func<T> change)
    {
        var result = default(T)!;
        GameFiles.Change(game, () => { result = change(); });
        return result;
    }

    private void ChangeAllOrNothing(Action change) => GameFiles.Change(game, change);

    private static void RequireReadable(IEnumerable<ProgressEditor> playthroughs)
    {
        foreach (var progress in playthroughs) progress.RequireReadable();
    }

    private static void RequireText(string text, string message)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException(message);
    }

    private static void RequireAmount(int? amount)
    {
        if (amount < 1) throw new ArgumentException("An amount has to be 1 or more.");
    }

    private static void RequireWebAddress(ListLink link)
    {
        if (!GameLibrary.IsWebUrl(link.Url))
            throw new ArgumentException("A link has to start with http:// or https://.");
    }
}