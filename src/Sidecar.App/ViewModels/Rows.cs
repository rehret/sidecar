using System.Collections.ObjectModel;

namespace Sidecar.App.ViewModels;

internal static class Rows
{
    /// <summary>Replaces only the rows that show something else now. A click is lost when its row is swapped halfway.</summary>
    public static void Keep<TRow>(ObservableCollection<TRow> rows, IReadOnlyList<TRow> wanted, Func<TRow, object> shows) =>
        Sync(rows, wanted, (a, b) => shows(a).Equals(shows(b)), row => row, (_, _) => { });

    /// <summary>Brings rows in line with items in place, so a row that stays keeps its focus and whatever is being typed in it.</summary>
    public static void Sync<TRow, TItem>(ObservableCollection<TRow> rows, IReadOnlyList<TItem> items,
        Func<TRow, TItem, bool> isFor, Func<TItem, TRow> create, Action<TRow, TItem> update)
    {
        // Rows that are gone come out first, so the ones after them don't have to move.
        for (var i = rows.Count - 1; i >= 0; i--) if (!items.Any(item => isFor(rows[i], item))) rows.RemoveAt(i);
        for (var i = 0; i < items.Count; i++)
        {
            var at = i;
            while (at < rows.Count && !isFor(rows[at], items[i])) at++;
            if (at == rows.Count) rows.Insert(i, create(items[i]));
            else if (at != i) rows.Move(at, i);
            update(rows[i], items[i]);
        }
        while (rows.Count > items.Count) rows.RemoveAt(rows.Count - 1);
    }
}
