namespace EQParser.Core;

public sealed class AbilityStat
{
    public required string Name { get; init; }
    public long Total { get; set; }
    public int Hits { get; set; }
    public int Misses { get; set; }
    public int Crits { get; set; }
    public long Max { get; set; }
    public long Min { get; set; } = long.MaxValue;
    public double Avg => Hits == 0 ? 0 : (double)Total / Hits;
    public double HitPct => Hits + Misses == 0 ? 0 : 100.0 * Hits / (Hits + Misses);
    public double CritPct => Hits == 0 ? 0 : 100.0 * Crits / Hits;
    public double Pct { get; set; }
    public long MinOrZero => Min == long.MaxValue ? 0 : Min;

    internal void AddHit(long amount, bool crit)
    {
        Total += amount; Hits++;
        if (crit) Crits++;
        if (amount > Max) Max = amount;
        if (amount < Min) Min = amount;
    }
}

public sealed class ActorStat
{
    public required string Name { get; init; }
    public long Total { get; set; }
    public double PerSecond { get; set; }
    public double Pct { get; set; }
    public int Hits { get; set; }
    public int Misses { get; set; }
    public int Crits { get; set; }
    public long Max { get; set; }
    public double HitPct => Hits + Misses == 0 ? 0 : 100.0 * Hits / (Hits + Misses);
    public double CritPct => Hits == 0 ? 0 : 100.0 * Crits / Hits;
    /// <summary>Damage taken only: how many attacks were avoided, by kind.</summary>
    public Dictionary<MissKind, int> Avoided { get; } = new();
    /// <summary>Healing only: heal over the target's max HP.</summary>
    public long Overheal { get; set; }
    public List<AbilityStat> Abilities { get; } = new();
    internal readonly Dictionary<string, AbilityStat> ByName = new(StringComparer.Ordinal);

    internal AbilityStat Ability(string name)
    {
        if (!ByName.TryGetValue(name, out var a)) { ByName[name] = a = new AbilityStat { Name = name }; Abilities.Add(a); }
        return a;
    }
}

public sealed class DeathMark
{
    public required string Name { get; init; }
    public required string KilledBy { get; init; }
    public int Second { get; init; }
    public bool Friendly { get; init; }
}

public sealed class EncounterReport
{
    /// <summary>The fights this report covers, oldest first. More than one = a combined report.</summary>
    public required IReadOnlyList<Encounter> Encounters { get; init; }
    public string Title => Encounters.Count == 1 ? Encounters[0].Title : $"{Encounters.Count} fights combined";
    public DateTime Start => Encounters[0].Start;
    public string Zone => string.Join(", ", Encounters.Select(e => e.Zone).Where(z => z.Length > 0).Distinct());
    /// <summary>Fight time only: gaps between combined fights are not counted.</summary>
    public int Seconds { get; init; }
    public long TotalDamage { get; set; }
    public long TotalTaken { get; set; }
    public long TotalHealing { get; set; }
    public List<ActorStat> Damage { get; } = new();
    public List<ActorStat> Taken { get; } = new();
    public List<ActorStat> Healing { get; } = new();
    /// <summary>Damage dealt per second, per attacker (index 0 = encounter start).</summary>
    public Dictionary<string, long[]> Timeline { get; } = new();
    public List<DeathMark> Deaths { get; } = new();
}

public static class Stats
{
    public static string AbilityLabel(CombatEvent e) => e.Kind switch
    {
        EventKind.Melee or EventKind.Miss => char.ToUpperInvariant(e.Ability[0]) + e.Ability[1..],
        EventKind.Dot => e.Ability + " (DoT)",
        EventKind.DamageShield => "Damage shield (" + e.Ability + ")",
        _ => e.Ability,
    };

    /// <summary>
    /// Builds all the numbers for one encounter, or several combined (their fight times are laid end to end).
    /// Call with the tracker locked.
    /// </summary>
    public static EncounterReport Build(IReadOnlyList<Encounter> encounters, EntityRegistry reg, bool combinePets)
    {
        var lengths = encounters.Select(e => Math.Max(1, (int)e.Duration.TotalSeconds)).ToArray();
        int secs = Math.Max(1, lengths.Sum());
        var r = new EncounterReport { Encounters = encounters, Seconds = secs };
        var dealt = new Dictionary<string, ActorStat>(StringComparer.Ordinal);
        var taken = new Dictionary<string, ActorStat>(StringComparer.Ordinal);
        var healed = new Dictionary<string, ActorStat>(StringComparer.Ordinal);

        ActorStat Get(Dictionary<string, ActorStat> d, List<ActorStat> list, string name)
        {
            if (!d.TryGetValue(name, out var a)) { d[name] = a = new ActorStat { Name = name }; list.Add(a); }
            return a;
        }

        int offset = 0;
        for (int n = 0; n < encounters.Count; offset += lengths[n], n++)
        foreach (var e in encounters[n].Events)
        {
            int sec = offset + Math.Clamp((int)(e.Time - encounters[n].Start).TotalSeconds, 0, lengths[n] - 1);
            switch (e.Kind)
            {
                case EventKind.Heal:
                {
                    var who = reg.CreditTo(e.Source, combinePets);
                    var a = Get(healed, r.Healing, who);
                    long over = e.Full > e.Amount ? e.Full - e.Amount : 0;
                    a.Total += e.Amount; a.Hits++; a.Overheal += over;
                    if (e.IsCrit) a.Crits++;
                    if (e.Amount > a.Max) a.Max = e.Amount;
                    a.Ability($"{e.Ability} → {e.Target}").AddHit(e.Amount, e.IsCrit);
                    r.TotalHealing += e.Amount;
                    break;
                }
                case EventKind.Death:
                    r.Deaths.Add(new DeathMark { Name = e.Target, KilledBy = e.Source, Second = sec, Friendly = reg.IsFriendly(e.Target) });
                    break;
                default:
                {
                    bool outgoing = !reg.IsFriendly(e.Target);
                    if (outgoing)
                    {
                        var who = reg.CreditTo(e.Source, combinePets);
                        var a = Get(dealt, r.Damage, who);
                        string label = AbilityLabel(e);
                        if (who != e.Source) label = $"{e.Source}: {label}";
                        var ab = a.Ability(label);
                        if (e.Kind == EventKind.Miss) { a.Misses++; ab.Misses++; break; }
                        a.Total += e.Amount; a.Hits++;
                        if (e.IsCrit) a.Crits++;
                        if (e.Amount > a.Max) a.Max = e.Amount;
                        ab.AddHit(e.Amount, e.IsCrit);
                        r.TotalDamage += e.Amount;
                        if (!r.Timeline.TryGetValue(who, out var tl)) r.Timeline[who] = tl = new long[secs];
                        tl[sec] += e.Amount;
                    }
                    else
                    {
                        var a = Get(taken, r.Taken, reg.CreditTo(e.Target, false));
                        var ab = a.Ability($"{e.Source}: {AbilityLabel(e)}");
                        if (e.Kind == EventKind.Miss)
                        {
                            a.Misses++; ab.Misses++;
                            a.Avoided[e.Miss] = a.Avoided.GetValueOrDefault(e.Miss) + 1;
                            break;
                        }
                        a.Total += e.Amount; a.Hits++;
                        if (e.IsCrit) a.Crits++;
                        if (e.Amount > a.Max) a.Max = e.Amount;
                        ab.AddHit(e.Amount, e.IsCrit);
                        r.TotalTaken += e.Amount;
                    }
                    break;
                }
            }
        }

        Finish(r.Damage, r.TotalDamage, secs);
        Finish(r.Taken, r.TotalTaken, secs);
        Finish(r.Healing, r.TotalHealing, secs);
        return r;
    }

    static void Finish(List<ActorStat> list, long total, int secs)
    {
        list.Sort((a, b) => b.Total.CompareTo(a.Total));
        foreach (var a in list)
        {
            a.PerSecond = (double)a.Total / secs;
            a.Pct = total == 0 ? 0 : 100.0 * a.Total / total;
            a.Abilities.Sort((x, y) => y.Total != x.Total ? y.Total.CompareTo(x.Total) : y.Misses.CompareTo(x.Misses));
            foreach (var ab in a.Abilities) ab.Pct = a.Total == 0 ? 0 : 100.0 * ab.Total / a.Total;
        }
        list.RemoveAll(a => a.Total == 0 && a.Hits == 0 && a.Misses == 0);
    }
}
