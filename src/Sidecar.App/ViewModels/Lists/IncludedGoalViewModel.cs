using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Reference;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>A goal that another goal or card includes.</summary>
public sealed class IncludedGoalViewModel(ListsViewModel owner, GoalOrCard bigger, Goal goal)
    : IncludedViewModel(owner, bigger)
{
    private Goal goal = goal;

    public override string Key => KeyOf(goal);
    public override string Name => goal.Definition.Title;
    public override bool CanStart => goal.Place == GoalPlace.Later;

    public override string Detail
    {
        get
        {
            var place = goal.Place switch
            {
                GoalPlace.Finished => "Finished",
                GoalPlace.Working => "Working on it",
                GoalPlace.Later => "Later",
                _ => null,
            };
            var needs = goal.GetTotals();
            var count = needs.Count == 0 || goal.IsFinished ? null : $"{needs.Count(n => n.Met)} of {needs.Count}";
            return string.Join(" · ", new[] { place, count }.Where(text => text is not null));
        }
    }

    protected override GoalOrCard Choice => ListsViewModel.AsChoice(goal);

    protected override void Take(IncludedViewModel fresh) => goal = ((IncludedGoalViewModel)fresh).goal;

    protected override void Refresh()
    {
        var screen = new ListScreenViewModel(Owner, goal.List);
        Rows.Sync(Needs, goal.Definition.Needs, (row, need) => Names.Same(row.Name, need.Name),
            need => new GoalNeedViewModel(screen, goal, need), (row, need) => row.Update(screen, goal, need));
        Rows.Keep(Links, LinkChipViewModel.For(Owner.GoalLinks(goal.Definition), "", Owner), link => link.Shows);
        OnPropertyChanged(string.Empty);
    }

    protected override void OpenIt() => Owner.OpenGoal(goal);
    protected override void StartIt() => Owner.Start(goal.List.Definition, goal.Definition.Title);
}