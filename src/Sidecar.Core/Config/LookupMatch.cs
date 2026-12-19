using Sidecar.Core.Lists;

namespace Sidecar.Core.Config;

/// <summary>Tells which look-up sites are still the same ones after they were changed.</summary>
public static class LookupMatch
{
    /// <summary>For each new site, the place among the old ones of the one it was. Null for one that's new. An old one is only used once.</summary>
    public static IReadOnlyList<int?> Of(IReadOnlyList<LookupConfig> sites, IReadOnlyList<LookupConfig> old)
    {
        var found = new int?[sites.Count];
        // The surest first, over all the sites, so none takes what another has a better claim to.
        Claim((site, was) => site.Url.Trim() == was.Url.Trim());
        Claim((site, was) => HasName(site, was) && IsThere(site, was));
        Claim(IsThere);
        Claim(HasName);
        return found;

        void Claim(Func<LookupConfig, LookupConfig, bool> isSame)
        {
            for (var i = 0; i < sites.Count; i++)
                found[i] ??= Enumerable.Range(0, old.Count).Where(at => !found.Contains(at) && isSame(sites[i], old[at])).Select(at => (int?)at).FirstOrDefault();
        }
    }

    private static bool IsThere(LookupConfig site, LookupConfig was) => was.IsAt(LookupConfig.Sample(site.Url));
    private static bool HasName(LookupConfig site, LookupConfig was) => !string.IsNullOrWhiteSpace(site.Name) && Names.Same(site.Name, was.Name);
}
