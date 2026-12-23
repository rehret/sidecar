using System.Text.Json;

namespace Sidecar.App.Services;

/// <summary>Works out how a site is searched from a search box that was right-clicked.</summary>
public static class SearchBox
{
    public const string MenuText = "Link names in Sidecar with this search";

    /// <summary>Part of what every page is asked to run: remembers what was right-clicked.</summary>
    public const string RememberScript = "window.addEventListener('contextmenu', e => window.__sidecarBox = e.composedPath()[0], true);";

    /// <summary>Run in the page: the address its form would go to with {name} typed in the box, what's typed there now, and where that is.</summary>
    public const string Script = """
        (() => {
          const box = window.__sidecarBox;
          if (!box || !('value' in box)) return '';
          const form = box.form;
          let address = null;
          if (form && box.name && (form.getAttribute('method') || 'get').toLowerCase() === 'get') {
            try {
              const to = new URL(form.getAttribute('action') || location.href, location.href);
              const parts = [];
              for (const [key, value] of new FormData(form))
                if (key !== box.name && typeof value === 'string' && value) parts.push(encodeURIComponent(key) + '=' + encodeURIComponent(value));
              parts.unshift(encodeURIComponent(box.name) + '={name}');
              address = to.origin + to.pathname + '?' + parts.join('&');
            } catch { }
          }
          const heading = [...document.querySelectorAll('h1')].map(h => h.innerText.trim()).find(t => t && t.length < 120);
          return JSON.stringify({ Form: address, Text: String(box.value), At: location.href, Heading: heading ?? null });
        })()
        """;

    /// <summary>What the page answered. Null when that can't be read.</summary>
    public static SearchBoxAnswer? ReadAnswer(string? answered)
    {
        try
        {
            if (answered is ['"', ..]) answered = JsonSerializer.Deserialize<string>(answered);
            return string.IsNullOrEmpty(answered) ? null : JsonSerializer.Deserialize<SearchBoxAnswer>(answered);
        }
        catch (JsonException) { return null; }
    }
}
