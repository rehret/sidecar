using System.Text.Json;

namespace Sidecar.App.Services.Pictures;

/// <summary>The scripts Sidecar runs in a page whose picture it takes, and what one of them answers.</summary>
public static class PageLayoutScript
{
    /// <summary>
    /// Run in a page that has settled: how large its view is, the picture it declares for previews, where the
    /// largest picture is that stands out, and where its own heading and what follows are. Menus and headers don't
    /// count, nor does what's behind text, nor one among equals, such as a gallery or the tiles of a map, nor ads. Answers nothing while the page loads, and "none" where it asks to sign in.
    /// </summary>
    public const string Script = """
        (() => {
          // Ads can keep a page loading for good, so one that has been there for a while will do.
          if (document.readyState !== 'complete' && (document.readyState === 'loading' || performance.now() < 8000)) return '';
          if (performance.getEntriesByType('navigation')[0]?.responseStatus >= 400) return 'none';
          if ([...document.querySelectorAll('input[type=password]')].some(i => i.getClientRects().length > 0)) return 'none';
          const wide = innerWidth, high = innerHeight, found = [];
          // A header with the page's own heading in it is part of what the page is about.
          const isMenu = e => { const h = e.closest('header,nav,footer,[role=banner],[role=navigation]'); return h && !(h.tagName === 'HEADER' && h.querySelector('h1')); };
          // What floats over the page, such as a video that follows along, or leads to another site is mostly ads.
          const isAd = e => {
            const link = e.closest('a[href]');
            const isPicture = link && /\.(png|jpe?g|webp|gif|avif)$/i.test(link.pathname);   // itself, only larger
            if (link && !isPicture && link.hostname && link.hostname.split('.').slice(-2).join('.') !== location.hostname.split('.').slice(-2).join('.')) return true;
            if (e.closest('ins,[id*=google_ads],[class*=advert],[id*=advert],[aria-label*=dvertisement]')) return true;
            for (let p = e; p && p !== document.body; p = p.parentElement) if (getComputedStyle(p).position === 'fixed') return true;
            return false;
          };
          const add = (e, behind) => {
            const r = e.getBoundingClientRect();
            const x = Math.max(r.left, 0), y = Math.max(r.top, 0), w = Math.min(r.right, wide) - x, h = Math.min(r.bottom, high) - y;
            if (w < 160 || h < 110 || w * h < r.width * r.height * .7 || w / h > 3.5 || w / h < .3 || w * h < wide * high * .04) return;
            if (isMenu(e) || e.closest('a')?.pathname === '/' || behind && w * h > wide * high * .6 || isAd(e)) return;
            const over = document.elementFromPoint(x + w / 2, y + h / 2);
            if (!over || over !== e && !e.contains(over) && (behind || !over.contains(e) && !e.parentElement?.contains(over))) return;
            found.push({ x, y, w, h });
          };
          for (const i of document.images) if (i.complete && i.naturalWidth >= 160) add(i);
          for (const e of document.querySelectorAll('canvas,video')) add(e);
          for (const e of [...document.querySelectorAll('div,section,figure,a,span')].slice(0, 5000))
            if (getComputedStyle(e).backgroundImage.includes('url(') && e.innerText.trim().length < 40) add(e, true);
          found.sort((a, b) => b.w * b.h - a.w * a.h);
          const best = found[0], inside = (a, b) => a.x >= b.x - 2 && a.y >= b.y - 2 && a.x + a.w <= b.x + b.w + 2 && a.y + a.h <= b.y + b.h + 2;
          const next = best && found.find(f => f !== best && !inside(f, best));
          let part = null;
          for (const e of document.querySelectorAll('h1')) {
            const r = e.getBoundingClientRect();
            if (r.width < 40 || r.height < 12 || r.top < 0 || r.left < 0 || r.top > high / 2 || isMenu(e) || e.closest('a')?.pathname === '/') continue;
            const x = Math.max(r.left - 16, 0), y = Math.max(r.top - 16, 0), w = Math.min(wide - x, 800), h = Math.min(high - y, w * 9 / 16);
            if (w >= 320 && h >= w / 3) { part = [x, y, w, h]; break; }
          }
          const alone = best && (!next || best.w * best.h >= next.w * next.h * 1.4);
          const declared = document.querySelector('meta[property="og:image"],meta[name="og:image"],meta[name="twitter:image"]')?.content;
          let address = null;
          try { if (declared) address = new URL(declared, location.href).href; } catch { }
          return JSON.stringify({ Width: wide, Declared: address, Best: alone ? [best.x, best.y, best.w, best.h] : null, Part: part });
        })()
        """;

    /// <summary>Run in a page: has it load a picture of its own, for a site that only gives them to its pages. Answers nothing until
    /// it's there, so it's run again; then the picture as a data address, or "none".</summary>
    public static string LoadScript(string address) => $$"""
        (() => {
          const key = Symbol.for('sidecar picture ' + {{JsonSerializer.Serialize(address)}});
          if (window[key] !== undefined) return window[key];
          window[key] = '';
          const image = new Image();
          image.onerror = () => window[key] = 'none';
          image.onload = () => {
            try {
              const canvas = document.createElement('canvas'), scale = Math.min(1, {{CardPicture.WidestPicture}} / image.naturalWidth);
              canvas.width = image.naturalWidth * scale;
              canvas.height = image.naturalHeight * scale;
              canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
              window[key] = canvas.toDataURL('image/webp', .9);
            } catch { window[key] = 'none'; }
          };
          image.src = {{JsonSerializer.Serialize(address)}};
          return '';
        })()
        """;

    /// <summary>The picture in what <see cref="LoadScript"/> answered, or null when it hasn't one.</summary>
    public static byte[]? ReadLoadedPicture(string? answer)
    {
        if (answer?.Trim('"') is not { } text) return null;
        if (!text.StartsWith("data:image/") || text.Length > PagePictures.LargestDownload) return null;
        var data = new byte[text.Length];
        var base64 = text[(text.IndexOf(',') + 1)..];
        return Convert.TryFromBase64String(base64, data, out var length) ? data[..length] : null;
    }
}
