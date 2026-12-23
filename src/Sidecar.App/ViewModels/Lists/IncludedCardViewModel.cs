using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Lists.Lookups;
using Sidecar.Core.Reference;

namespace Sidecar.App.ViewModels.Lists;

/// <summary>A card without a goal that a goal or another card includes.</summary>
public sealed class IncludedCardViewModel(ListsViewModel owner, GoalOrCard bigger, ReferenceCard card)
    : IncludedViewModel(owner, bigger)
{
    private ReferenceCard card = card;

    public override string Key => $"card {card.Id.ToLowerInvariant()}";
    public override string Name => card.Name;

    public override string Detail
    {
        get
        {
            var kind = card.Item.File is null ? "Web page" : "Reference";
            var needs = card.GetTotals();
            var count = needs.Count == 0 ? null : $"{needs.Count(n => n.Met)} of {needs.Count}";
            return string.Join(" · ", new[] { kind, count }.Where(text => text is not null));
        }
    }

    protected override GoalOrCard Choice => new(card.Item);

    protected override void Take(IncludedViewModel fresh) => card = ((IncludedCardViewModel)fresh).card;

    protected override void Refresh()
    {
        Needs.Clear();
        var page = card.Item;
        var links = page.File is null
            ? LinkChipViewModel.For(
                Owner.Look.Choose(LookUps.BeforeColon(page.Name), [new ListLink(page.Name, page.Url!)], []), "", Owner)
            : [];
        Rows.Keep(Links, links, link => link.Shows);
        OnPropertyChanged(string.Empty);
    }

    protected override void OpenIt() => Owner.OpenCard?.Invoke(card.Id);
}