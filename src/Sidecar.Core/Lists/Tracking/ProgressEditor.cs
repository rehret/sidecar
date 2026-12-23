using Sidecar.Core.Config;
using Sidecar.Core.IO;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;
using Sidecar.Core.Yaml;

namespace Sidecar.Core.Lists.Tracking;

/// <summary>
/// Every change to one playthrough's progress: what's held, where goals stand, and what was used up finishing them.
/// Goals are found as the files have them at that moment.
/// </summary>
/// <param name="today">The day to write on what changes; the computer's own when not given.</param>
public sealed class ProgressEditor(string game, string playthrough, DateOnly? today = null)
{
    private DateOnly Today => today ?? DateOnly.FromDateTime(DateTime.Now);

    // ---- what's held ----

    /// <summary>Sets how many are held. Going up is dated today; going down leaves the date.</summary>
    public void SetHave(ItemKey item, int amount)
    {
        var progress = Read();
        var date = amount > progress.Of(item) ? Today : progress.DateOf(item);
        SetHave(item, amount, date);
    }

    /// <summary>Sets how many are held, and the day that was, to put back what was there.</summary>
    public void SetHave(ItemKey item, int amount, DateOnly? date) => Edit(file => file.SetHeld(item, amount, date));

    /// <summary>Gives something held that nothing needs to another need.</summary>
    public void ReattachHave(ItemKey held, ItemKey item) => MoveHeld(held, item);

    /// <summary>Gives what's held of one thing to another, or with null drops it.</summary>
    internal void MoveHeld(ItemKey from, ItemKey? to)
    {
        if (from == to) return;
        var progress = Read();
        if (progress.Of(from) == 0) return;
        Edit(file =>
        {
            if (to is not null)
            {
                var amount = Math.Max(progress.Of(from), progress.Of(to));
                file.SetHeld(to, amount, Day.Later(progress.DateOf(from), progress.DateOf(to)));
            }

            file.SetHeld(from, 0, null);
        });
    }

    // ---- where goals stand ----

    /// <summary>
    /// Records whether a goal is done. One that isn't finished anymore is worked on, and needs everything again, also
    /// what it used up.
    /// </summary>
    public void SetState(GoalListDefinition list, string title, bool done)
    {
        var before = FindRecord(list.File, title);
        var unchanged = before is not null && before.Done == done;
        var record = before ?? new GoalProgress(list.File, title, GoalPlace.Working);
        PutRecord(record with
        {
            Place = done ? GoalPlace.Finished : GoalPlace.Working,
            OddPlace = null,
            Date = unchanged ? before!.Date : Today,
            Spent = done && before is not null ? before.Spent : [],
        });
    }

    /// <summary>Ticks a goal, and takes what it requires and uses up off what's held. One write, so it's all or nothing.</summary>
    public Finished Finish(GoalListDefinition list, string title)
    {
        var goal = FindGoal(ReadPlaythrough(), list, title);
        var definition = goal.List.Definition;
        var before = goal.Progress;
        var progress = goal.List.Playthrough.Progress;
        if (goal.IsFinished) return new Finished(definition, goal.Definition.Title, [], before);
        var spent = goal.RequiredItems
            .Where(requirement => requirement.Consumed)
            .Select(requirement => (requirement.Item,
                Amount: Math.Min(requirement.Count, progress.Of(requirement.Item)),
                Date: progress.DateOf(requirement.Item)))
            .Where(item => item.Amount > 0)
            .ToList();
        var record = before ?? new GoalProgress(definition.File, goal.Definition.Title, GoalPlace.Working);
        Edit(file =>
        {
            foreach (var (item, amount, date) in spent) file.SetHeld(item, progress.Of(item) - amount, date);
            file.PutRecord(record with { Place = GoalPlace.Finished, OddPlace = null, Date = Today });
        });
        return new Finished(definition, goal.Definition.Title, spent, before);
    }

    /// <summary>Gives back what finishing took. What was held or spent since still counts.</summary>
    public void Undo(Finished finished)
    {
        var now = Read();
        Edit(file =>
        {
            foreach (var (item, amount, date) in finished.Spent)
            {
                var total = (int)Math.Min(int.MaxValue, (long)now.Of(item) + amount);
                file.SetHeld(item, total, Day.Later(date, now.DateOf(item)));
            }

            file.PutRecord(finished.Before ?? new GoalProgress(finished.List.File, finished.Title, GoalPlace.Working));
        });
    }

    /// <summary>Takes goals out of Later.</summary>
    public Started Start(IReadOnlyList<(GoalListDefinition List, string Title)> goals)
    {
        var current = ReadPlaythrough();
        var changes = GameFiles.Change(game, () => Edit(file =>
        {
            foreach (var (list, title) in goals)
            {
                if (FindGoal(current, list, title).Progress is { Place: GoalPlace.Later } record)
                    file.PutRecord(record with { Place = GoalPlace.Working, OddPlace = null });
            }
        }));
        return new Started(changes);
    }

    /// <summary>Puts a goal in Later. A finished one stays finished.</summary>
    public void PutInLater(GoalListDefinition list, string title)
    {
        var goal = FindGoal(ReadPlaythrough(), list, title);
        if (goal.IsFinished) return;
        var record = goal.Progress ??
                     new GoalProgress(goal.List.Definition.File, goal.Definition.Title, GoalPlace.Working);
        PutRecord(record with { Place = GoalPlace.Later, OddPlace = null });
    }

    // ---- what's used up on finished goals ----

    /// <summary>
    /// Got something that's nice to have for goals that are finished: it's used up on them, and what's left of the
    /// amount is held.
    /// </summary>
    public void Spend(ItemShortfall need, int amount)
    {
        var progress = Read();
        Edit(file =>
        {
            var left = amount;
            foreach (var (list, title, takes) in need.ForFinished)
            {
                var record = FindRecord(progress, list.File, title) ?? throw new GameChangedException();
                var spentBefore = record.Spent.Where(spent => Names.Same(spent.Name, need.Item.Name))
                    .Sum(spent => spent.Amount);
                var others = record.Spent.Where(spent => !Names.Same(spent.Name, need.Item.Name));
                file.PutRecord(record with { Spent = [.. others, new SpentNeed(need.Item.Name, spentBefore + takes)] });
                left -= takes;
            }

            var date = left > progress.Of(need.Item) ? Today : progress.DateOf(need.Item);
            file.SetHeld(need.Item, Math.Max(0, left), date);
        });
    }

    /// <summary>Takes back that something was used up on a finished goal, for a tick that was a mistake.</summary>
    public void Unspend(GoalListDefinition list, string title, string need)
    {
        if (FindRecord(list.File, title) is not { } record) return;
        PutRecord(record with { Spent = record.Spent.Where(spent => !Names.Same(spent.Name, need)).ToList() });
    }

    /// <summary>Renames something used up on finished goals, except where the name is the goal's own part.</summary>
    internal void RenameSpent(string name, string newName)
    {
        var lists = ListFiles.Lists(game, playthrough);
        foreach (var record in Read().Entries.Where(record => record.Spent.Any(spent => Names.Same(spent.Name, name))))
        {
            var list = lists.FirstOrDefault(list =>
                string.Equals(list.File, record.List, StringComparison.OrdinalIgnoreCase));
            var needs = list?.Goals.FirstOrDefault(goal => Names.Same(goal.Title, record.Title))?.Needs;
            var isPart = needs?.Any(need => need.GoalSpecific && Names.Same(need.Name, name)) == true;
            if (!isPart) PutRecord(RenameSpent(record, name, newName));
        }
    }

    /// <summary>Renames something used up on one goal.</summary>
    internal void RenameSpentOn(string list, string title, string name, string newName)
    {
        if (FindRecord(list, title) is { Spent.Count: > 0 } record) PutRecord(RenameSpent(record, name, newName));
    }

    private static GoalProgress RenameSpent(GoalProgress record, string name, string newName) =>
        record with
        {
            Spent = record.Spent
                .Select(spent => Names.Same(spent.Name, name) ? spent with { Name = newName } : spent).ToList()
        };

    // ---- progress that matches no goal ----

    /// <summary>Gives progress that matched no goal to one that's in the list, with the parts it had.</summary>
    public void Reattach(GoalListDefinition list, GoalProgress leftover, string title) => GameFiles.Change(game, () =>
    {
        var parts = FindParts(Read(), leftover.List, leftover.Title);
        Edit(file =>
        {
            file.RemoveRecords(leftover.List, leftover.Title);
            file.PutRecord(leftover with { List = list.File, Title = title });
        });
        foreach (var part in parts) MoveHeld(part, part with { List = list.File, Goal = title });
    });

    /// <summary>Drops progress that matches no goal.</summary>
    public void Forget(GoalProgress leftover) => ForgetGoal(leftover.List, leftover.Title);

    /// <summary>Drops a goal's record and its parts.</summary>
    internal void ForgetGoal(string list, string title)
    {
        var progress = Read();
        var parts = FindParts(progress, list, title);
        if (parts.Count == 0 && FindRecord(progress, list, title) is null) return;
        Edit(file =>
        {
            file.RemoveRecords(list, title);
            foreach (var part in parts) file.SetHeld(part, 0, null);
        });
    }

    /// <summary>
    /// Copies a goal's record and parts to its new list or title. The old ones stay until <see cref="ForgetGoal"/>,
    /// so a failure in between loses nothing.
    /// </summary>
    internal void CopyGoal(string list, string title, string newList, string newTitle)
    {
        var progress = Read();
        var record = FindRecord(progress, list, title);
        var parts = FindParts(progress, list, title);
        if (record is null && parts.Count == 0) return;
        Edit(file =>
        {
            if (record is not null) file.PutRecord(record with { List = newList, Title = newTitle });
            foreach (var part in parts)
            {
                // A part keeps how its goal's title was written when only the list changes.
                var goal = Names.Same(part.Goal!, newTitle) ? part.Goal : newTitle;
                file.SetHeld(part with { List = newList, Goal = goal }, progress.Of(part), progress.DateOf(part));
            }
        });
    }

    internal bool HasRecord(string list, string title) => FindRecord(list, title) is not null;

    internal void PutRecord(GoalProgress record) => Edit(file => file.PutRecord(record));

    private GoalProgress? FindRecord(string list, string title) => FindRecord(Read(), list, title);

    /// <summary>The record that counts: the last one for the goal.</summary>
    private static GoalProgress? FindRecord(Progress progress, string list, string title) =>
        progress.Entries.LastOrDefault(record =>
            string.Equals(record.List, list, StringComparison.OrdinalIgnoreCase) && Names.Same(record.Title, title));

    private static List<ItemKey> FindParts(Progress progress, string list, string title) =>
        progress.Held.Where(item =>
            item.IsPart && string.Equals(item.List, list, StringComparison.OrdinalIgnoreCase) &&
            Names.Same(item.Goal!, title)).ToList();

    // ---- reading and writing ----

    internal Progress Read() => ListFiles.LoadProgress(game, playthrough);

    private Playthrough ReadPlaythrough() => new(ListFiles.Lists(game, playthrough), Read());

    /// <summary>The goal as the files have it now. Throws when its list or the goal is gone.</summary>
    private static Goal FindGoal(Playthrough current, GoalListDefinition list, string title)
    {
        var sameList = current.Lists.FirstOrDefault(candidate =>
            string.Equals(candidate.Definition.Path, list.Path, StringComparison.OrdinalIgnoreCase));
        return sameList?.FindGoal(title) ?? throw new GameChangedException();
    }

    /// <summary>Checked before a change that spans files, so it doesn't stop halfway or leave out what it couldn't read.</summary>
    internal void RequireReadable()
    {
        if (Read() is { Readable: false } progress)
            throw new IOException(
                $"Playthrough \"{progress.Name}\": {progress.Problems[0]} Fix that first; nothing was changed.");
    }

    /// <summary>Makes changes in one write. Writing into a game folder that was renamed or deleted elsewhere would bring it back.</summary>
    internal void Edit(Action<ProgressFile> change)
    {
        if (!Directory.Exists(game))
            throw new DirectoryNotFoundException("The game's folder no longer exists; nothing was changed.");
        ProgressFile.Edit(ListFiles.ProgressPath(game, playthrough), change);
    }
}