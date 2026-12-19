using System.Text.Json;
using Sidecar.Core.Config;
using Sidecar.Core.Lists;

namespace Sidecar.App.Services;

/// <summary>Works out how a site is searched from a search box that was right-clicked.</summary>
public static class SearchBox
{
    public const string MenuText = "Link names in Sidecar with this search";

    /// <summary>Part of what every page is asked to run: remembers what was right-clicked.</summary>
    public const string Remember = "window.addEventListener('contextmenu', e => window.__sidecarBox = e.composedPath()[0], true);";

    /// <summary>Run in the page: the address its form would go to with {name} typed in the box, and what's typed there now.</summary>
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
          return JSON.stringify({ Form: address, Text: String(box.value), At: location.href });
        })()
        """;

    private sealed record Answer(string? Form, string? Text, string? At);

    /// <summary>The address to look names up at. Null when the page doesn't tell.</summary>
    public static string? FormIn(string? answered)
    {
        try
        {
            if (answered is ['"', ..]) answered = JsonSerializer.Deserialize<string>(answered);
            if (string.IsNullOrEmpty(answered) || JsonSerializer.Deserialize<Answer>(answered) is not { } page) return null;
            return page.Form is { } form && LookupConfig.IsUsable(form) ? form : LookUps.FormOf(page.At ?? "", page.Text ?? "");
        }
        catch (JsonException) { return null; }
    }
}
