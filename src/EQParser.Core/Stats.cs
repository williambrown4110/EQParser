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
    /// <summary>Total over the length of the selected fights, like the player's own figure.</summary>
    public double PerSecond { get; set; }
    public long MinOrZero => Min == long.MaxValue ? 0 : Min;

    /// <summary>How many hits carried each special tag from the log's brackets: Double Bow Shot, Twincast, Flurry...</summary>
    public Dictionary<string, int> Specials { get; } = new(StringComparer.Ordinal);
    public string SpecialsText => string.Join("   ", Specials.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}"));

    internal void AddHit(long amount, bool crit, string mods = "")
    {
        Total += amount; Hits++;
        if (crit) Crits++;
        if (amount > Max) Max = amount;
        if (amount < Min) Min = amount;
        if (mods.Length > 0)
            foreach (var tag in SpecialTags.Of(mods)) Specials[tag] = Specials.GetValueOrDefault(tag) + 1;
    }
}

/// <summary>Splits the log's "(Lucky Critical Double Bow Shot)" text into its tags.</summary>
public static class SpecialTags
{
    static readonly string[] Phrases =
    [
        "Double Bow Shot", "Crippling Blow", "Finishing Blow", "Slay Undead", "Wild Rampage", "Deadly Strike",
    ];

    /// <summary>"Critical" is left out: the crit columns already count it.</summary>
    public static List<string> Of(string mods)
    {
        var tags = new List<string>();
        foreach (var p in Phrases)
        {
            int i = mods.IndexOf(p, StringComparison.Ordinal);
            if (i < 0) continue;
            tags.Add(p);
            mods = mods.Remove(i, p.Length);
        }
        foreach (var word in mods.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (word != "Critical") tags.Add(word);
        return tags;
    }
}

public sealed class ActorStat
{
    public required string Name { get; init; }
    /// <summary>"46 Rogue", "Rogue" or empty.</summary>
    public string Class { get; set; } = "";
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
    /// <summary>
    /// Seconds this character was doing something: seconds with activity, plus the gaps between them of 10 seconds
    /// or less. Longer pauses are left out. The rates above still use the whole fight.
    /// </summary>
    public int ActiveSeconds { get; set; }
    /// <summary>Active time as a share of the fight time.</summary>
    public double ActivePct { get; set; }
    /// <summary>Seconds with activity: encounter number in the high half, second within it in the low half.</summary>
    internal readonly HashSet<long> Busy = new();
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

public sealed class SpellCastStat
{
    public required string Name { get; init; }
    public int Casts { get; set; }
    public int Interrupted { get; set; }
    public int Fizzled { get; set; }
    public int Resisted { get; set; }
    /// <summary>Casts that were not interrupted or fizzled.</summary>
    public int Finished => Math.Max(0, Casts - Interrupted - Fizzled);
}

/// <summary>What one character (or NPC) cast during the fight.</summary>
public sealed class CasterStat
{
    public required string Name { get; init; }
    public string Class { get; set; } = "";
    public bool Friendly { get; init; }
    public int Casts { get; set; }
    public int Interrupted { get; set; }
    public int Fizzled { get; set; }
    public int Resisted { get; set; }
    /// <summary>Times this character woke a mesmerized mob.</summary>
    public int MezBroken { get; set; }
    public List<SpellCastStat> Spells { get; } = new();
    internal readonly Dictionary<string, SpellCastStat> ByName = new(StringComparer.Ordinal);

    internal SpellCastStat Spell(string name)
    {
        if (!ByName.TryGetValue(name, out var a)) { ByName[name] = a = new SpellCastStat { Name = name }; Spells.Add(a); }
        return a;
    }
}

public sealed class CastMark
{
    public required string Caster { get; init; }
    public required string Spell { get; init; }
    public int Second { get; init; }
}

/// <summary>One line of what happened to a character just before it died.</summary>
public sealed class DeathLine
{
    /// <summary>Seconds before the death, as "-3s".</summary>
    public required string When { get; init; }
    public required string Who { get; init; }
    public required string What { get; init; }
    /// <summary>Damage as a negative number, healing as a positive one.</summary>
    public long Amount { get; init; }
}

public sealed class DeathInfo
{
    public DateTime Time { get; init; }
    public required string Name { get; init; }
    public string Class { get; init; } = "";
    public required string KilledBy { get; init; }
    public required string Fight { get; init; }
    /// <summary>Damage taken in the last seconds before the death.</summary>
    public long Taken { get; set; }
    public long Healed { get; set; }
    public long BiggestHit { get; set; }
    public List<DeathLine> Lines { get; } = new();
}

/// <summary>One stretch of the report's seconds during which a spell or discipline with a duration was up.</summary>
public sealed class BuffBar
{
    public required string Caster { get; init; }
    public required string Spell { get; init; }
    public int Start { get; init; }
    public int End { get; init; }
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
    /// <summary>Damage the group took per second.</summary>
    public long[] TakenTimeline { get; init; } = [];
    public List<CasterStat> Casters { get; } = new();
    /// <summary>Our own casts, for the timeline.</summary>
    public List<CastMark> CastMarks { get; } = new();
    /// <summary>Deaths on our side, with what led to each.</summary>
    public List<DeathInfo> DeathInfos { get; } = new();
    /// <summary>Our spells and disciplines that last a while, as bars over the fight time.</summary>
    public List<BuffBar> Buffs { get; } = new();
}

public static class Stats
{
    /// <summary>Whose row an action goes on: the pet's owner when pets are combined, the group when grouping.</summary>
    public static string Credit(EntityRegistry reg, string name, bool combinePets, bool byGroup)
    {
        string who = reg.CreditTo(name, combinePets);
        if (!byGroup) return who;
        string group = reg.GroupOf(reg.OwnerOf(who) ?? who);
        return group.Length > 0 ? "Group: " + group : who;
    }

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
    public static EncounterReport Build(IReadOnlyList<Encounter> encounters, EntityRegistry reg, bool combinePets, NameMask? mask = null,
        bool byGroup = false)
    {
        string N(string name) => mask?.Of(name) ?? name;
        string Credit(string name, bool pets) => Stats.Credit(reg, name, pets, byGroup);
        var casts = new List<(string Caster, string Spell, DateTime Time, int Seconds)>();
        var lengths = encounters.Select(e => Math.Max(1, (int)e.Duration.TotalSeconds)).ToArray();
        int secs = Math.Max(1, lengths.Sum());
        var r = new EncounterReport { Encounters = encounters, Seconds = secs, TakenTimeline = new long[secs] };
        var casters = new Dictionary<string, CasterStat>(StringComparer.Ordinal);
        CasterStat Caster(string name)
        {
            if (!casters.TryGetValue(name, out var c))
            {
                casters[name] = c = new CasterStat { Name = N(name), Friendly = reg.IsFriendly(name), Class = reg.ClassOf(name) };
                r.Casters.Add(c);
            }
            return c;
        }
        var dealt = new Dictionary<string, ActorStat>(StringComparer.Ordinal);
        var taken = new Dictionary<string, ActorStat>(StringComparer.Ordinal);
        var healed = new Dictionary<string, ActorStat>(StringComparer.Ordinal);

        ActorStat Get(Dictionary<string, ActorStat> d, List<ActorStat> list, string name)
        {
            if (!d.TryGetValue(name, out var a)) { d[name] = a = new ActorStat { Name = N(name), Class = reg.ClassOf(name) }; list.Add(a); }
            return a;
        }

        int offset = 0;
        for (int n = 0; n < encounters.Count; offset += lengths[n], n++)
        for (int i = 0; i < encounters[n].Events.Count; i++)
        {
            var e = encounters[n].Events[i];
            int sec = offset + Math.Clamp((int)(e.Time - encounters[n].Start).TotalSeconds, 0, lengths[n] - 1);
            long busy = ((long)n << 32) | (uint)(sec - offset);
            switch (e.Kind)
            {
                case EventKind.Heal:
                {
                    var who = Credit(e.Source, combinePets);
                    var a = Get(healed, r.Healing, who);
                    a.Busy.Add(busy);
                    long over = e.Full > e.Amount ? e.Full - e.Amount : 0;
                    a.Total += e.Amount; a.Hits++; a.Overheal += over;
                    if (e.IsCrit) a.Crits++;
                    if (e.Amount > a.Max) a.Max = e.Amount;
                    string heal = $"{e.Ability} → {N(e.Target)}";
                    if (who != e.Source) heal = $"{N(e.Source)}: {heal}";
                    a.Ability(heal).AddHit(e.Amount, e.IsCrit, e.Mods);
                    r.TotalHealing += e.Amount;
                    break;
                }
                case EventKind.Death:
                    r.Deaths.Add(new DeathMark { Name = N(e.Target), KilledBy = N(e.Source), Second = sec, Friendly = reg.IsFriendly(e.Target) });
                    if (reg.IsFriendly(e.Target)) r.DeathInfos.Add(Death(encounters[n], i, reg, N));
                    break;
                case EventKind.Cast:
                {
                    var c = Caster(e.Source);
                    c.Casts++; c.Spell(e.Ability).Casts++;
                    if (c.Friendly) r.CastMarks.Add(new CastMark { Caster = N(e.Source), Spell = e.Ability, Second = sec });
                    if (c.Friendly && reg.Spells?.DurationOf(e.Ability) is int lasts and >= MinBuffSeconds)
                        casts.Add((N(e.Source), e.Ability, e.Time, lasts));
                    break;
                }
                case EventKind.Interrupt:
                case EventKind.Fizzle:
                {
                    var c = Caster(e.Source);
                    if (e.Kind == EventKind.Interrupt) { c.Interrupted++; c.Spell(e.Ability).Interrupted++; }
                    else { c.Fizzled++; c.Spell(e.Ability).Fizzled++; }
                    // The cast never landed: take its bar away again.
                    string caster = N(e.Source);
                    int last = casts.FindLastIndex(x => x.Caster == caster && x.Spell == e.Ability && (e.Time - x.Time).TotalSeconds is >= 0 and <= 30);
                    if (last >= 0) casts.RemoveAt(last);
                    break;
                }
                case EventKind.Resist: { var c = Caster(e.Source); c.Resisted++; c.Spell(e.Ability).Resisted++; break; }
                case EventKind.Awaken: Caster(e.Source).MezBroken++; break;
                case EventKind.Loot: break;
                default:
                {
                    bool outgoing = !reg.IsFriendly(e.Target);
                    if (outgoing)
                    {
                        var who = Credit(e.Source, combinePets);
                        var a = Get(dealt, r.Damage, who);
                        a.Busy.Add(busy);
                        string label = AbilityLabel(e);
                        if (who != e.Source) label = $"{N(e.Source)}: {label}";
                        var ab = a.Ability(label);
                        if (e.Kind == EventKind.Miss) { a.Misses++; ab.Misses++; break; }
                        a.Total += e.Amount; a.Hits++;
                        if (e.IsCrit) a.Crits++;
                        if (e.Amount > a.Max) a.Max = e.Amount;
                        ab.AddHit(e.Amount, e.IsCrit, e.Mods);
                        r.TotalDamage += e.Amount;
                        string shown = N(who);
                        if (!r.Timeline.TryGetValue(shown, out var tl)) r.Timeline[shown] = tl = new long[secs];
                        tl[sec] += e.Amount;
                    }
                    else
                    {
                        var a = Get(taken, r.Taken, Credit(e.Target, false));
                        a.Busy.Add(busy);
                        var ab = a.Ability($"{N(e.Source)}: {AbilityLabel(e)}");
                        if (e.Kind == EventKind.Miss)
                        {
                            a.Misses++; ab.Misses++;
                            a.Avoided[e.Miss] = a.Avoided.GetValueOrDefault(e.Miss) + 1;
                            break;
                        }
                        a.Total += e.Amount; a.Hits++;
                        if (e.IsCrit) a.Crits++;
                        if (e.Amount > a.Max) a.Max = e.Amount;
                        ab.AddHit(e.Amount, e.IsCrit, e.Mods);
                        r.TotalTaken += e.Amount;
                        r.TakenTimeline[sec] += e.Amount;
                    }
                    break;
                }
            }
        }

        // A spell stays up in real time, so it can cover part of a later fight too: one bar per fight it overlaps.
        foreach (var c in casts)
        {
            var until = c.Time.AddSeconds(c.Seconds);
            int at = 0;
            for (int n = 0; n < encounters.Count; at += lengths[n], n++)
            {
                int from = (int)Math.Floor((c.Time - encounters[n].Start).TotalSeconds);
                int to = (int)Math.Ceiling((until - encounters[n].Start).TotalSeconds);
                if (to <= 0 || from >= lengths[n]) continue;
                r.Buffs.Add(new BuffBar { Caster = c.Caster, Spell = c.Spell, Start = at + Math.Max(0, from), End = at + Math.Min(lengths[n], to) });
            }
        }

        Finish(r.Damage, r.TotalDamage, secs);
        Finish(r.Taken, r.TotalTaken, secs);
        Finish(r.Healing, r.TotalHealing, secs);
        r.Casters.Sort((a, b) => a.Friendly != b.Friendly ? b.Friendly.CompareTo(a.Friendly) : b.Casts.CompareTo(a.Casts));
        foreach (var c in r.Casters) c.Spells.Sort((a, b) => b.Casts.CompareTo(a.Casts));
        return r;
    }

    /// <summary>Shorter effects than this (nukes with a one-tick rider, stuns) are not worth a bar.</summary>
    const int MinBuffSeconds = 12;

    /// <summary>Seconds with activity plus the gaps of 10 seconds or less between them, per fight.</summary>
    static int ActiveSeconds(HashSet<long> busy)
    {
        if (busy.Count == 0) return 0;
        var keys = busy.ToArray();
        Array.Sort(keys);
        int total = 1;
        for (int i = 1; i < keys.Length; i++)
        {
            long gap = keys[i] - keys[i - 1];
            total += (keys[i] >> 32) == (keys[i - 1] >> 32) && gap <= 10 ? (int)gap : 1;
        }
        return total;
    }

    /// <summary>How long before a death the story of it starts.</summary>
    const int DeathWindow = 12;

    /// <summary>The hits and heals a character took in the seconds before the death event at <paramref name="at"/>.</summary>
    static DeathInfo Death(Encounter enc, int at, EntityRegistry reg, Func<string, string> N)
    {
        var d = enc.Events[at];
        var info = new DeathInfo
        {
            Time = d.Time, Name = N(d.Target), KilledBy = N(d.Source), Fight = enc.Title,
            Class = reg.ClassOf(d.Target) is { Length: > 0 } c ? c : reg.OwnerOf(d.Target) is { } o ? N(o) + "'s pet" : "",
        };
        // Events are close to time order but not exactly (several logs): look a little past the death too.
        for (int i = Math.Min(enc.Events.Count - 1, at + 20); i >= 0; i--)
        {
            var e = enc.Events[i];
            double before = (d.Time - e.Time).TotalSeconds;
            if (before > DeathWindow + 3) break;
            if (before < 0 || before > DeathWindow || e.Target != d.Target) continue;
            if (e.IsDamage)
            {
                info.Taken += e.Amount;
                if (e.Amount > info.BiggestHit) info.BiggestHit = e.Amount;
                info.Lines.Add(new DeathLine { When = $"-{before:0}s", Who = N(e.Source), What = AbilityLabel(e), Amount = -e.Amount });
            }
            else if (e.Kind == EventKind.Heal)
            {
                info.Healed += e.Amount;
                info.Lines.Add(new DeathLine { When = $"-{before:0}s", Who = N(e.Source), What = "Heal: " + e.Ability, Amount = e.Amount });
            }
        }
        return info;
    }

    static void Finish(List<ActorStat> list, long total, int secs)
    {
        list.Sort((a, b) => b.Total.CompareTo(a.Total));
        foreach (var a in list)
        {
            a.PerSecond = (double)a.Total / secs;
            a.ActiveSeconds = Math.Min(secs, ActiveSeconds(a.Busy));
            a.ActivePct = 100.0 * a.ActiveSeconds / secs;
            a.Pct = total == 0 ? 0 : 100.0 * a.Total / total;
            a.Abilities.Sort((x, y) => y.Total != x.Total ? y.Total.CompareTo(x.Total) : y.Misses.CompareTo(x.Misses));
            foreach (var ab in a.Abilities)
            {
                ab.Pct = a.Total == 0 ? 0 : 100.0 * ab.Total / a.Total;
                ab.PerSecond = (double)ab.Total / secs;
            }
        }
        list.RemoveAll(a => a.Total == 0 && a.Hits == 0 && a.Misses == 0);
    }
}
