using CommunityToolkit.Mvvm.Input;
using Sidecar.Core.Notes;

namespace Sidecar.App.ViewModels;

/// <summary>A note that links to what's in view.</summary>
public sealed partial class MentionViewModel(NoteMention mention, Action<NoteMention> open)
{
    public NoteMention Shows => mention;
    public string Title => mention.Title;
    /// <summary>The line with the link, when it says more than the link itself.</summary>
    public string Line => mention.Text;

    [RelayCommand] private void Open() => open(mention);

    public static IReadOnlyList<MentionViewModel> For(IEnumerable<NoteMention> mentions, Action<NoteMention> open) => mentions.Select(m => new MentionViewModel(m, open)).ToList();
}
