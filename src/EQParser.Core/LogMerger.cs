namespace EQParser.Core;

/// <summary>
/// Removes duplicates when several characters' logs record the same action.
/// An event from log L matches an earlier event with the same key within <see cref="Window"/>
/// seconds that L has not already claimed; otherwise it is new. Two identical hits in the
/// same second from one log therefore stay two hits.
/// </summary>
public sealed class LogMerger
{
    readonly record struct Key(EventKind Kind, string Source, string Target, long Amount, string Ability, MissKind Miss);

    sealed class Entry
    {
        public required CombatEvent Event;
        public ulong Claimed;
    }

    /// <summary>Clients stamp the same action up to a couple of seconds apart.</summary>
    public int Window { get; init; } = 2;

    readonly Dictionary<Key, List<Entry>> _recent = new();
    readonly Dictionary<string, int> _logBit = new(StringComparer.Ordinal);
    DateTime _latest = DateTime.MinValue;
    DateTime _lastPrune = DateTime.MinValue;

    public long Duplicates { get; private set; }

    /// <summary>Returns the event if it is new, or null if another log already reported it.</summary>
    public CombatEvent? Add(CombatEvent e)
    {
        if (!_logBit.TryGetValue(e.LogOwner, out int bit))
            _logBit[e.LogOwner] = bit = Math.Min(_logBit.Count, 63);
        ulong mask = 1UL << bit;

        if (e.Time > _latest) _latest = e.Time;
        if ((_latest - _lastPrune).TotalSeconds > 10) Prune();

        var key = new Key(e.Kind, e.Source, e.Target, e.Amount, e.Ability, e.Miss);
        if (!_recent.TryGetValue(key, out var list)) _recent[key] = list = new List<Entry>(2);

        foreach (var x in list)
        {
            if ((x.Claimed & mask) != 0) continue;
            if (Math.Abs((x.Event.Time - e.Time).TotalSeconds) > Window) continue;
            x.Claimed |= mask;
            // Different logs can show different detail; keep the most complete.
            if (x.Event.Mods.Length < e.Mods.Length) x.Event.Mods = e.Mods;
            if (x.Event.Full < e.Full) x.Event.Full = e.Full;
            if (x.Event.DamageType.Length == 0) x.Event.DamageType = e.DamageType;
            Duplicates++;
            return null;
        }
        list.Add(new Entry { Event = e, Claimed = mask });
        return e;
    }

    void Prune()
    {
        _lastPrune = _latest;
        var cutoff = _latest.AddSeconds(-(Window + 8));
        List<Key>? empty = null;
        foreach (var (k, list) in _recent)
        {
            list.RemoveAll(x => x.Event.Time < cutoff);
            if (list.Count == 0) (empty ??= []).Add(k);
        }
        if (empty != null) foreach (var k in empty) _recent.Remove(k);
    }
}
