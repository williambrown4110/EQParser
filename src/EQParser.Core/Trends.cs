namespace EQParser.Core;

/// <summary>One fight in the trend chart: each character's DPS in it.</summary>
public sealed class TrendPoint
{
    public required Encounter Encounter { get; init; }
    public required string Title { get; init; }
    public DateTime Start { get; init; }
    public int Seconds { get; init; }
    /// <summary>Damage per second of fight time, by character (or group).</summary>
    public Dictionary<string, double> Dps { get; } = new(StringComparer.Ordinal);
    public double Total { get; set; }
}

/// <summary>Each character's DPS fight by fight, to see whether a change moved the numbers.</summary>
public static class Trends
{
    /// <summary>Call with the tracker locked. Fights where our side did no damage are left out.</summary>
    public static List<TrendPoint> Build(IEnumerable<Encounter> encounters, EntityRegistry reg, bool combinePets,
        NameMask? mask = null, bool byGroup = false)
    {
        var points = new List<TrendPoint>();
        var damage = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var enc in encounters)
        {
            damage.Clear();
            foreach (var e in enc.Events)
            {
                if (!e.IsDamage || reg.IsFriendly(e.Target) || !reg.IsFriendly(e.Source)) continue;
                string who = Stats.Credit(reg, e.Source, combinePets, byGroup);
                damage[who] = damage.GetValueOrDefault(who) + e.Amount;
            }
            if (damage.Count == 0) continue;
            int secs = Math.Max(1, (int)enc.Duration.TotalSeconds);
            var p = new TrendPoint { Encounter = enc, Title = enc.Title, Start = enc.Start, Seconds = secs };
            foreach (var (who, dmg) in damage)
            {
                string shown = mask?.Of(who) ?? who;
                p.Dps[shown] = p.Dps.GetValueOrDefault(shown) + (double)dmg / secs;
                p.Total += (double)dmg / secs;
            }
            points.Add(p);
        }
        return points;
    }
}
