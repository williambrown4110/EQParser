namespace EQParser.Core;

/// <summary>One NPC from first hit until it dies or goes quiet.</summary>
public sealed class Fight
{
    public required string Npc;
    public DateTime Start;
    public DateTime End;
    public bool Dead;
    public string KilledBy = "";
}

/// <summary>Fights that overlap or follow each other closely, e.g. a pull with adds.</summary>
public sealed class Encounter
{
    public int Id;
    public DateTime Start;
    public DateTime End;
    public string Zone = "";
    public readonly List<Fight> Fights = new();
    /// <summary>Every event in this encounter: damage both ways, misses, heals and deaths.</summary>
    public readonly List<CombatEvent> Events = new();
    public long DamageDealt;

    public TimeSpan Duration => End - Start + TimeSpan.FromSeconds(1);

    public string Title
    {
        get
        {
            var names = Fights.GroupBy(f => f.Npc).Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key).ToList();
            return names.Count switch
            {
                0 => "(nothing)",
                <= 2 => string.Join(", ", names),
                _ => $"{names[0]}, {names[1]} +{names.Count - 2} more",
            };
        }
    }
}

/// <summary>
/// Groups merged combat events into fights (one per NPC) and encounters (overlapping fights).
/// Not thread-safe: callers lock <see cref="SyncRoot"/>.
/// </summary>
public sealed class FightTracker
{
    public object SyncRoot { get; } = new();
    public EntityRegistry Registry { get; } = new();
    public List<Encounter> Encounters { get; } = new();

    /// <summary>An NPC nobody touched for this long is a new fight next time.</summary>
    public TimeSpan FightTimeout { get; set; } = TimeSpan.FromSeconds(30);
    /// <summary>A fight starting within this long of the last activity joins the same encounter.</summary>
    public TimeSpan EncounterGap { get; set; } = TimeSpan.FromSeconds(6);

    readonly Dictionary<string, Fight> _active = new(StringComparer.Ordinal);
    readonly Dictionary<Fight, Encounter> _encounterOf = new();
    string _zone = "";
    int _nextId = 1;

    public Encounter? Current => Encounters.Count > 0 ? Encounters[^1] : null;

    public void Add(ParsedLine p)
    {
        switch (p.Kind)
        {
            case InfoKind.PetOwner: Registry.AddPet(p.Name, p.Owner); break;
            case InfoKind.Zone: _zone = p.Name; break;
            case InfoKind.Combat when p.Event != null: Add(p.Event); break;
        }
    }

    public void Add(CombatEvent e)
    {
        var reg = Registry;
        if (e.Kind == EventKind.Heal) { AddHeal(e); return; }
        if (e.Kind == EventKind.Death) { AddDeath(e); return; }

        if (e.Source == LineParser.Unknown) { AddUnattributed(e); return; }

        bool srcF = reg.IsFriendly(e.Source), tgtF = reg.IsFriendly(e.Target);
        string? npc = null;
        bool mayStart = true;
        if (srcF && !tgtF) npc = e.Target;
        else if (tgtF && !srcF) npc = e.Source;
        else if (!srcF && !tgtF)
        {
            // Neither side known: a swarm pet or unknown helper on one of our mobs counts; otherwise ignore.
            mayStart = false;
            if (Active(e.Target, e.Time) != null && EntityRegistry.LooksLikePlayer(e.Source)) npc = e.Target;
            else if (Active(e.Source, e.Time) != null && EntityRegistry.LooksLikePlayer(e.Target)) npc = e.Source;
        }
        if (npc == null) return;

        var fight = Active(npc, e.Time);
        if (fight == null && _active.TryGetValue(npc, out var dead) && dead.Dead
            && Math.Abs((e.Time - dead.End).TotalSeconds) <= 1)
        {
            // Another log's copy of the last hits can arrive just after the death line:
            // it belongs to the fight that just ended, not to a new one.
            var den = _encounterOf[dead];
            den.Events.Add(e);
            if (e.IsDamage && srcF) den.DamageDealt += e.Amount;
            return;
        }
        if (fight == null)
        {
            if (!mayStart) return;
            fight = new Fight { Npc = npc, Start = e.Time, End = e.Time };
            _active[npc] = fight;
            var enc = Current;
            if (enc == null || e.Time - enc.End > EncounterGap && !enc.Fights.Any(f => !f.Dead && e.Time - f.End <= EncounterGap))
            {
                enc = new Encounter { Id = _nextId++, Start = e.Time, End = e.Time, Zone = _zone };
                Encounters.Add(enc);
            }
            enc.Fights.Add(fight);
            _encounterOf[fight] = enc;
        }
        if (e.Time > fight.End) fight.End = e.Time;
        var en = _encounterOf[fight];
        if (e.Time > en.End) en.End = e.Time;
        if (e.Time < en.Start) en.Start = e.Time;
        en.Events.Add(e);
        if (e.IsDamage && srcF) en.DamageDealt += e.Amount;
    }

    Fight? Active(string npc, DateTime t) =>
        _active.TryGetValue(npc, out var f) && !f.Dead && t - f.End <= FightTimeout ? f : null;

    /// <summary>Damage whose source the log does not name: never starts a fight, only joins one in progress.</summary>
    void AddUnattributed(CombatEvent e)
    {
        if (Active(e.Target, e.Time) is { } f)
        {
            var en = _encounterOf[f];
            en.Events.Add(e);
            return;
        }
        var enc = Current;
        if (enc != null && Registry.IsFriendly(e.Target) && e.Time >= enc.Start && e.Time <= enc.End.AddSeconds(3))
            enc.Events.Add(e);
    }

    void AddHeal(CombatEvent e)
    {
        // Healing a friendly makes the healer an ally too (mercenaries, other players in group), and vice versa.
        bool unknown = e.Source == LineParser.Unknown;
        if (!unknown && Registry.IsFriendly(e.Source) && EntityRegistry.LooksLikePlayer(e.Target)) Registry.AddAlly(e.Target);
        else if (!unknown && Registry.IsFriendly(e.Target) && EntityRegistry.LooksLikePlayer(e.Source)) Registry.AddAlly(e.Source);
        if (!Registry.IsFriendly(e.Source) && !Registry.IsFriendly(e.Target)) return;
        var enc = Current;
        if (enc != null && e.Time >= enc.Start.AddSeconds(-3) && e.Time <= enc.End.AddSeconds(3))
            enc.Events.Add(e);
    }

    void AddDeath(CombatEvent e)
    {
        if (Registry.IsFriendly(e.Target))
        {
            var enc = Current;
            if (enc != null && e.Time <= enc.End.AddSeconds(10)) enc.Events.Add(e);
            return;
        }
        if (_active.TryGetValue(e.Target, out var f) && !f.Dead && e.Time - f.End <= FightTimeout)
        {
            f.Dead = true;
            f.KilledBy = e.Source;
            if (e.Time > f.End) f.End = e.Time;
            var en = _encounterOf[f];
            if (e.Time > en.End) en.End = e.Time;
            en.Events.Add(e);
        }
    }
}
