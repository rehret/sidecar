using Avalonia.Controls;
using Sidecar.App.ViewModels;
using Sidecar.App.ViewModels.Lists;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;

namespace Sidecar.App.Views;

/// <summary>What can be done with a goal or a need where only a line of it shows: in the panel and on home.</summary>
internal static class RowMenus
{
    public static IEnumerable<Control> ForGoal(ListsViewModel lists, Goal goal)
    {
        var row = new GoalRowViewModel(new ListScreenViewModel(lists, goal.List), goal);
        yield return Menus.Item(goal.Definition.Card is null ? "Show it in its list" : "Show it", () => lists.OpenGoal(goal));
        foreach (var link in Links(lists, lists.GoalLinks(goal.Definition))) yield return link;
        yield return new Separator();
        if (row.CanStart) yield return Menus.Item("Start", () => row.StartCommand.Execute(null));
        yield return Menus.Item(row.DoneText, () => row.ToggleDoneCommand.Execute(null));
        if (row.IsWorking) yield return Menus.Item("Put in Later", () => row.PutInLaterCommand.Execute(null));
        yield return Menus.Item("Add link...", () => row.AddLinkCommand.Execute(null));
        yield return Menus.Item("Notes...", () => row.EditNotesCommand.Execute(null));
        yield return Menus.Item("Edit...", () => row.EditCommand.Execute(null));
        yield return Menus.Item("Copy name", () => row.CopyNameCommand.Execute(null));
    }

    public static IEnumerable<Control> ForNeed(ListsViewModel lists, ItemShortfall need)
    {
        foreach (var link in Links(lists, lists.LinksOf(need.Item, need.Links))) yield return link;
        var goals = lists.GoalsOf(need);
        foreach (var goal in goals) yield return Menus.Item($"Show {goal.Definition.Title}", () => lists.OpenGoal(goal));
        yield return new Separator();
        yield return Menus.Item(need.Met ? "I don't have it" : "I have it", () => lists.Tick(need));
        // Needed by several, these would have to say which one they're for.
        if (goals is [var only] && only.Definition.Needs.FirstOrDefault(n => Names.Same(n.Name, need.Item.Name)) is { } own)
        {
            var row = new GoalNeedViewModel(new ListScreenViewModel(lists, only.List), only, own);
            yield return Menus.Item("Add link...", () => row.AddLinkCommand.Execute(null));
            yield return Menus.Item("Edit...", () => row.EditCommand.Execute(null));
        }
        yield return Menus.Item("Copy name", () => lists.CopyName(need.Item.Name));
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
