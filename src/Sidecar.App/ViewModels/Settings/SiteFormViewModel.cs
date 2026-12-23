using CommunityToolkit.Mvvm.ComponentModel;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Lookups;

namespace Sidecar.App.ViewModels.Settings;

/// <summary>
/// The form for a look-up site. It takes an address with a place for the name in it, or the address of any page
/// on the site with the name that page is about, and shows where that leads for something in the lists.
/// </summary>
/// <param name="start">The site as it is, or null for a new one.</param>
/// <param name="others">The other sites, whose names are taken.</param>
/// <param name="sample">A name from the lists, to try it with.</param>
public sealed partial class SiteFormViewModel(LookupConfig? start, IReadOnlyList<LookupConfig> others, string sample) : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem))] private string? name = start?.Name ?? "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem), nameof(Example), nameof(AsksAbout), nameof(NameHint))] private string? address = start?.Url ?? "";
    /// <summary>The name that the page at the address is about.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem), nameof(Example), nameof(NameHint))] private string? about = "";

    public bool IsNew => start is null;

    private string Typed
    {
        get
        {
            var typed = (Address ?? "").Trim();
            return typed.Length > 0 && !typed.Contains("://") && typed.Contains('.') ? "https://" + typed : typed;
        }
    }

    /// <summary>An ordinary page was given, so Sidecar has to be told which name is in its address.</summary>
    public bool AsksAbout => !Typed.Contains('{') && GameLibrary.IsWebUrl(Typed);

    private AddressForm? Learned => AsksAbout && !string.IsNullOrWhiteSpace(About) ? LookUps.FormOf(Typed, About) : null;
    private string? Url => LookupConfig.IsUsable(Typed) ? Typed : Learned?.Url;

    /// <summary>What it's called when no name is typed.</summary>
    public string NameHint => Url is { } url && LookupSites.NameFor(url) is { Length: > 0 } made ? made : "What its links are called";

    /// <summary>Where it leads for a name in the lists.</summary>
    public string? Example => Url is not { } url ? null
        : $"\"{sample}\" opens {LookupConfig.For(url, sample)}" + (AsksAbout && LookUps.HasNumber(url) ? "\nThe number in it may belong only to the page you gave. If so, this doesn't work for this site." : "");

    /// <summary>What's wrong with what was typed so far.</summary>
    public string? Problem => Typed.Length == 0 ? null
        : others.FirstOrDefault(o => Names.Same(o.Name, Name ?? "")) is { } same && Names.Key(same.Name).Length > 0 ? $"Another site is called \"{same.Name}\" already."
        : Url is { } url ? others.FirstOrDefault(o => o.Url.Trim() == url) is { } there ? $"{there.Name} has this address already." : null
        : Learned is { IsUnclear: true } ? "One word doesn't show how the site writes longer names. Use a page about something with two words or more."
        : Learned is not null ? "That name isn't in this address, so Sidecar can't tell how the site writes names. Use a page that has its name in the address."
        : AsksAbout ? null
        : Typed.Contains('{') ? $"The name goes in one place, written {LookupConfig.Place}, {LookupConfig.Others}."
        : "That isn't a web address.";

    /// <summary>What's missing, when it's to be used as it is.</summary>
    public string? Missing => Typed.Length == 0 ? "Type or paste an address first." : Problem ?? (Url is null ? "Type the name that page is about." : null);

    public LookupConfig? Site => Missing is null ? new LookupConfig { Name = (Name ?? "").Trim(), Url = Url! } : null;
}
