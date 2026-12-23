using Sidecar.Core.Config;

namespace Sidecar.App.Services;

/// <summary>When each playthrough was played, kept while Sidecar runs. The window saves it in window.json.</summary>
/// <param name="layout">The window as it was left, with the sessions it saved.</param>
public sealed class PlaySessions(Func<DateTime> clock, WindowLayout layout)
{
    private Dictionary<string, PlayRecord> records = Keep(layout.Sessions ?? new Dictionary<string, PlayRecord>());

    /// <summary>Something changed; true when it's worth saving at once, such as a new session.</summary>
    public event Action<bool>? Changed;

    public IReadOnlyDictionary<string, PlayRecord> Records
    {
        get => new Dictionary<string, PlayRecord>(records);
        set => records = Keep(value);
    }

    /// <summary>The records that hold something, a file being able to hold nulls.</summary>
    private static Dictionary<string, PlayRecord> Keep(IReadOnlyDictionary<string, PlayRecord> saved) =>
        saved.Where(r => r.Value is not null).ToDictionary(r => r.Key, r => r.Value, StringComparer.OrdinalIgnoreCase);

    public static string BuildKey(string game, string playthrough) => $"{game}/{playthrough}";

    public PlayRecord FindRecord(string key) => records.GetValueOrDefault(key) ?? new PlayRecord();

    public void SetRecord(string key, PlayRecord record)
    {
        var before = FindRecord(key);
        if (before == record) return;
        records[key] = record;
        var sessionStartChanged = before.Current?.Start != record.Current?.Start;
        var sessionWritten = before.Current?.Written != record.Current?.Written;
        var previousChanged = before.Previous != record.Previous;
        Changed?.Invoke(sessionStartChanged || sessionWritten || previousChanged);
    }

    /// <summary>Notes that the playthrough was used now. True when that started a session.</summary>
    public bool RecordUse(string key, string? pageTitle = null, string? pageUrl = null, string? pageHome = null)
    {
        var starts = FindRecord(key).Now(clock()) is null;
        SetRecord(key, FindRecord(key).Active(clock(), pageTitle, pageUrl, pageHome));
        return starts;
    }

    /// <summary>Drops what's gone, so a new playthrough in the same folder doesn't take over its record.</summary>
    /// <param name="exists">Given a game's folder and a playthrough's, whether that playthrough is still there.</param>
    public void KeepExisting(Func<string, string, bool> exists)
    {
        var kept = new Dictionary<string, PlayRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, record) in records)
        {
            var slash = key.IndexOf('/');
            if (slash <= 0) continue;
            if (exists(key[..slash], key[(slash + 1)..])) kept[key] = record;
        }
        records = kept;
    }

    /// <summary>Follows games whose folders were renamed. One that was moved wins over what a deleted game left under that name.</summary>
    /// <param name="folderNow">Given a game's folder, what it's called now, or null when it's gone.</param>
    public void FollowRenamedGames(Func<string, string?> folderNow)
    {
        var followed = new Dictionary<string, PlayRecord>(StringComparer.OrdinalIgnoreCase);
        var takenByMoved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, record) in records)
        {
            var slash = Math.Max(0, key.IndexOf('/'));
            var game = key[..slash];
            var folder = folderNow(game) ?? game;
            var wasMoved = !string.Equals(folder, game, StringComparison.OrdinalIgnoreCase);
            var newKey = folder + key[slash..];
            // Otherwise the later record of two under one name wins, as they were before.
            if (!wasMoved && takenByMoved.Contains(newKey)) continue;
            followed[newKey] = record;
            if (wasMoved) takenByMoved.Add(newKey);
        }
        records = followed;
    }
}
