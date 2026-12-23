using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Needs;

namespace Sidecar.App.Services.Dialogs;

/// <summary>The forms for goals in lists: a goal, its needs, its links, grouping and starting one from a card. An interface so view models don't touch windows.</summary>
public interface IGoalDialogs
{
    /// <summary>Asks for a goal's title and the name it's looked up by.</summary>
    Task<GoalAnswer?> EditGoal(GoalAnswer goal);
    /// <summary>Asks what a need should be.</summary>
    Task<RequirementChange?> EditNeed(RequirementChange need);
    /// <summary>Asks for a link: a new one, or changes to the one given.</summary>
    Task<ListLink?> EditLink(string to, ListLink? link = null);
    /// <summary>Asks which goals become needs of one goal.</summary>
    /// <param name="groupable">The goals that can be ticked.</param>
    /// <param name="goalTitles">Every goal in the list, suggested as the goal to group under.</param>
    /// <param name="goal">The goal to group under, as first filled in.</param>
    Task<GroupChoice?> GroupGoals(IReadOnlyList<string> groupable, IReadOnlyList<string> goalTitles, string goal);
    /// <summary>Asks what to call a goal, how to look it up and which list it goes in.</summary>
    Task<StartAnswer?> StartGoal(StartForm form);
}
