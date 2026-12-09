namespace EQParser.Core;

public enum GainKind { Xp, Level, Aa, Coin, Sale, Loot }

/// <summary>Something a character gained outside the damage numbers: experience, a level, coin or an item.</summary>
public sealed class Gain
{
    public DateTime Time;
    public string Owner = "";
    public string Zone = "";
    public GainKind Kind;
    /// <summary>Xp: percent of a level. Level: the new level. Aa: points. Coin and Sale: copper. Loot: quantity.</summary>
    public double Value;
    /// <summary>Loot and Sale: the item.</summary>
    public string Text = "";
}

public sealed class CharProgress
{
    public required string Name { get; init; }
    public string Zone { get; init; } = "";
    public int Kills { get; set; }
    /// <summary>Percent of a level gained.</summary>
    public double Xp { get; set; }
    public double ActiveSeconds { get; set; }
    public double XpPerHour => ActiveSeconds < 60 ? 0 : Xp * 3600 / ActiveSeconds;
    public int Levels { get; set; }
    public int Level { get; set; }
    public int Aa { get; set; }
    public double Plat { get; set; }
    public double Sold { get; set; }
    public int Items { get; set; }
}

public sealed class ZoneProgress
{
    public required string Zone { get; init; }
    public DateTime First { get; set; }
    public DateTime Last { get; set; }
    /// <summary>Time spent earning experience: breaks longer than 10 minutes are left out.</summary>
    public double ActiveSeconds { get; set; }
    public string ActiveText => $"{(int)(ActiveSeconds / 3600)}h {(int)(ActiveSeconds / 60) % 60:00}m";
    public int Kills { get; set; }
    public double KillsPerHour => ActiveSeconds < 60 ? 0 : Kills * 3600 / ActiveSeconds;
    /// <summary>Average over the characters: percent of a level per hour.</summary>
    public double XpPerHour { get; set; }
    public int Levels { get; set; }
    public int Aa { get; set; }
    public double Plat { get; set; }
    public double PlatPerHour => ActiveSeconds < 60 ? 0 : Plat * 3600 / ActiveSeconds;
    public double Sold { get; set; }
    public int Items { get; set; }
    public List<CharProgress> Characters { get; } = new();
    public List<LootStat> Loot { get; } = new();
}

public sealed class LootStat
{
    public required string Item { get; init; }
    public long Count { get; set; }
    public string From { get; set; } = "";
}

public static class Progress
{
    /// <summary>A longer wait than this between two kills is a break, not hunting time.</summary>
    public const double BreakSeconds = 600;

    /// <summary>Experience, coin and loot per zone, for everything at or after <paramref name="since"/>.</summary>
    public static List<ZoneProgress> Build(IReadOnlyList<Gain> gains, DateTime since, NameMask? mask = null)
    {
        var zones = new Dictionary<string, ZoneProgress>(StringComparer.Ordinal);
        var chars = new Dictionary<(string, string), CharProgress>();
        var lastXp = new Dictionary<string, (DateTime Time, string Zone)>(StringComparer.Ordinal);
        var loot = new Dictionary<(string, string), LootStat>();

        foreach (var g in gains)
        {
            if (g.Time < since) continue;
            string zone = g.Zone.Length > 0 ? g.Zone : "(zone not known yet)";
            if (!zones.TryGetValue(zone, out var z)) zones[zone] = z = new ZoneProgress { Zone = zone, First = g.Time };
            z.Last = g.Time;
            if (!chars.TryGetValue((zone, g.Owner), out var c))
            {
                chars[(zone, g.Owner)] = c = new CharProgress { Name = mask?.Of(g.Owner) ?? g.Owner, Zone = zone };
                z.Characters.Add(c);
            }
            switch (g.Kind)
            {
                case GainKind.Xp:
                    c.Xp += g.Value; c.Kills++;
                    if (lastXp.TryGetValue(g.Owner, out var prev) && prev.Zone == zone)
                    {
                        double gap = (g.Time - prev.Time).TotalSeconds;
                        if (gap <= BreakSeconds) c.ActiveSeconds += gap;
                    }
                    lastXp[g.Owner] = (g.Time, zone);
                    break;
                case GainKind.Level: c.Levels++; c.Level = (int)g.Value; z.Levels++; break;
                case GainKind.Aa: c.Aa += (int)g.Value; z.Aa += (int)g.Value; break;
                case GainKind.Coin: c.Plat += g.Value / 1000; z.Plat += g.Value / 1000; break;
                case GainKind.Sale: c.Sold += g.Value / 1000; z.Sold += g.Value / 1000; break;
                case GainKind.Loot:
                    c.Items += (int)g.Value; z.Items += (int)g.Value;
                    if (!loot.TryGetValue((zone, g.Text), out var l)) { loot[(zone, g.Text)] = l = new LootStat { Item = g.Text }; z.Loot.Add(l); }
                    l.Count += (long)g.Value;
                    break;
            }
        }

        foreach (var z in zones.Values)
        {
            var earning = z.Characters.Where(c => c.ActiveSeconds >= 60).ToList();
            z.ActiveSeconds = earning.Count == 0 ? 0 : earning.Max(c => c.ActiveSeconds);
            z.Kills = z.Characters.Count == 0 ? 0 : z.Characters.Max(c => c.Kills);
            z.XpPerHour = earning.Count == 0 ? 0 : earning.Average(c => c.XpPerHour);
            z.Characters.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            z.Loot.Sort((a, b) => b.Count.CompareTo(a.Count));
        }
        return zones.Values.OrderByDescending(z => z.Last).ToList();
    }
}

public sealed class MobStat
{
    public required string Name { get; init; }
    public string Zone { get; init; } = "";
    public int Fights { get; set; }
    public int Kills { get; set; }
    public double AvgSeconds { get; set; }
    public int Fastest { get; set; }
    public int Slowest { get; set; }
    /// <summary>Average damage it took to kill: close to its hit points.</summary>
    public double AvgDamage { get; set; }
    public double AvgDps { get; set; }
    /// <summary>Average percent of a level one kill gave each character.</summary>
    public double AvgXp { get; set; }
    /// <summary>Experience per second of fighting it: which mobs are worth the time.</summary>
    public double XpPerMinute => AvgSeconds <= 0 ? 0 : AvgXp * 60 / AvgSeconds;
    public DateTime LastSeen { get; set; }
}

public static class MobHistory
{
    /// <summary>Every NPC fought at or after <paramref name="since"/>, with how long it takes to kill. Call with the tracker locked.</summary>
    public static List<MobStat> Build(IReadOnlyList<Encounter> encounters, DateTime since)
    {
        var mobs = new Dictionary<(string, string), MobStat>();
        var sums = new Dictionary<MobStat, (double Secs, double Damage, double Xp, int XpKills)>();
        foreach (var enc in encounters)
        {
            if (enc.End < since) continue;
            foreach (var f in enc.Fights)
            {
                if (f.Damage == 0) continue;
                if (!mobs.TryGetValue((f.Npc, enc.Zone), out var m))
                {
                    mobs[(f.Npc, enc.Zone)] = m = new MobStat { Name = f.Npc, Zone = enc.Zone, Fastest = int.MaxValue };
                    sums[m] = default;
                }
                m.Fights++;
                if (f.End > m.LastSeen) m.LastSeen = f.End;
                if (!f.Dead) continue;
                int secs = Math.Max(1, (int)(f.End - f.Start).TotalSeconds + 1);
                m.Kills++;
                if (secs < m.Fastest) m.Fastest = secs;
                if (secs > m.Slowest) m.Slowest = secs;
                var s = sums[m];
                s.Secs += secs; s.Damage += f.Damage;
                if (f.XpCount > 0) { s.Xp += f.XpSum / f.XpCount; s.XpKills++; }
                sums[m] = s;
            }
        }
        foreach (var (m, s) in sums)
        {
            if (m.Kills == 0) { m.Fastest = 0; continue; }
            m.AvgSeconds = s.Secs / m.Kills;
            m.AvgDamage = s.Damage / m.Kills;
            m.AvgDps = s.Secs <= 0 ? 0 : s.Damage / s.Secs;
            m.AvgXp = s.XpKills == 0 ? 0 : s.Xp / s.XpKills;
        }
        return mobs.Values.OrderByDescending(m => m.Kills).ThenByDescending(m => m.LastSeen).ToList();
    }
}
