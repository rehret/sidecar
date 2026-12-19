using Avalonia.Controls;
using Sidecar.App.ViewModels;
using Sidecar.Core.Lists;

namespace Sidecar.App.Views;

/// <summary>What can be done with a goal or a need where only a line of it shows: in the panel and on home.</summary>
internal static class RowMenus
{
    public static IEnumerable<Control> ForGoal(ListsViewModel lists, GameList list, ListEntry entry)
    {
        var row = new EntryRowViewModel(new ListScreenViewModel(lists, list), entry);
        yield return Menus.Item(entry.Card is null ? "Show it in its list" : "Show it", () => lists.OpenGoal(list, entry));
        foreach (var link in Links(lists, lists.GoalLinks(entry))) yield return link;
        yield return new Separator();
        if (list.Stages.Count > 2)
        {
            var stages = Menus.Submenu("Stage");
            foreach (var stage in list.Stages) stages.Items.Add(Menus.Item(stage, () => lists.SetStage(list, entry.Title, stage)));
            yield return stages;
        }
        yield return Menus.Item(row.DoneText, () => row.ToggleDoneCommand.Execute(null));
        if (!row.IsFinished && !row.IsLater) yield return Menus.Item("Put in Later", () => row.PutInLaterCommand.Execute(null));
        yield return Menus.Item("Add link...", () => row.AddLinkCommand.Execute(null));
        yield return Menus.Item("Notes...", () => row.EditNotesCommand.Execute(null));
        yield return Menus.Item("Rename...", () => row.RenameCommand.Execute(null));
        yield return Menus.Item("Copy name", () => row.CopyNameCommand.Execute(null));
    }

    public static IEnumerable<Control> ForNeed(ListsViewModel lists, OpenNeed need)
    {
        foreach (var link in Links(lists, lists.LinksOf(need.Need, need.Links))) yield return link;
        var goals = lists.GoalsOf(need);
        foreach (var (list, entry) in goals) yield return Menus.Item($"Show {entry.Title}", () => lists.OpenGoal(list, entry));
        yield return new Separator();
        yield return Menus.Item(need.Met ? "I don't have it" : "I have it", () => lists.Tick(need));
        // Needed by several, these would have to say which one they're for.
        if (goals is [var (only, goal)] && goal.Needs.FirstOrDefault(n => Names.Same(n.Name, need.Need.Name)) is { } own)
        {
            var row = new EntryNeedViewModel(new ListScreenViewModel(lists, only), goal, own);
            yield return Menus.Item("Add link...", () => row.AddLinkCommand.Execute(null));
            yield return Menus.Item("Amount...", () => row.ChangeAmountCommand.Execute(null));
            yield return Menus.Item("Rename...", () => row.RenameCommand.Execute(null));
        }
        yield return Menus.Item("Copy name", () => lists.CopyName(need.Need.Name));
    }

    private static IEnumerable<Control> Links(ListsViewModel lists, IReadOnlyList<ListLink> links)
    {
        foreach (var chip in LinkChipViewModel.For(links, "", lists))
        {
            var menu = Menus.Submenu(chip.Name);
            menu.Items.Add(Menus.Item("Open", () => chip.OpenCommand.Execute(null)));
            menu.Items.Add(Menus.Item("Open in your browser", () => chip.OpenInBrowserCommand.Execute(null)));
            menu.Items.Add(Menus.Item("Copy link", () => chip.CopyCommand.Execute(null)));
            if (chip.CanEdit) menu.Items.Add(Menus.Item("Change the address...", () => chip.EditCommand.Execute(null)));
            if (chip.IsFound) menu.Items.Add(Menus.Item("Wrong page? Pick another...", () => chip.FixCommand.Execute(null)));
            yield return menu;
        }
    }
}
