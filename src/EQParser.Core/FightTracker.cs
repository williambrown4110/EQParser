namespace EQParser.Core;

/// <summary>One NPC from first hit until it dies or goes quiet.</summary>
public sealed class Fight
{
    public required string Npc;
    public DateTime Start;
    public DateTime End;
    public bool Dead;
    public string KilledBy = "";
    /// <summary>All damage it took.</summary>
    public long Damage;
    /// <summary>Experience lines seen for this kill: sum of percents and how many characters reported one.</summary>
    public double XpSum;
    public int XpCount;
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
    /// <summary>Everything gained outside combat numbers, in time order.</summary>
    public List<Gain> Gains { get; } = new();
    readonly Dictionary<string, string> _zoneOf = new(StringComparer.Ordinal);
    /// <summary>Casts just before a fight starts (the pull) are added to it when it does.</summary>
    readonly List<CombatEvent> _recentCasts = new();
    readonly List<(DateTime Time, double Pct)> _pendingXp = new();
    Fight? _lastDead;
    string _zone = "";
    int _nextId = 1;

    internal void WriteState(Action<string> str)
    {
        str(_nextId.ToString()); str(_zone);
        str(_zoneOf.Count.ToString());
        foreach (var (owner, zone) in _zoneOf) { str(owner); str(zone); }
    }

    internal void ReadState(Func<string> str)
    {
        _nextId = int.Parse(str()); _zone = str();
        for (int n = int.Parse(str()); n > 0; n--) { var owner = str(); _zoneOf[owner] = str(); }
    }

    /// <summary>Takes over a tracker read from the store. Fights in it are finished: new hits start new ones.</summary>
    internal void TakeFrom(FightTracker t)
    {
        Registry.CopyFrom(t.Registry);
        Encounters.AddRange(t.Encounters);
        Gains.AddRange(t.Gains);
        _nextId = Math.Max(t._nextId, Encounters.Count == 0 ? 1 : Encounters.Max(e => e.Id) + 1);
        _zone = t._zone;
        foreach (var (owner, zone) in t._zoneOf) _zoneOf[owner] = zone;
    }

    string ZoneOf(string owner) => _zoneOf.TryGetValue(owner, out var z) ? z : _zone;

    void AddGain(DateTime time, string owner, GainKind kind, double value, string text = "") =>
        Gains.Add(new Gain { Time = time, Owner = owner, Zone = ZoneOf(owner), Kind = kind, Value = value, Text = text });

    public Encounter? Current => Encounters.Count > 0 ? Encounters[^1] : null;

    public void Add(ParsedLine p)
    {
        switch (p.Kind)
        {
            case InfoKind.PetOwner: Registry.AddPet(p.Name, p.Owner); break;
            case InfoKind.Zone: _zone = p.Name; _zoneOf[p.LogOwner] = p.Name; break;
            case InfoKind.Who: Registry.SetClass(p.Name, p.Text, (int)p.Value, sure: true); break;
            case InfoKind.Level:
                AddGain(p.Time, p.LogOwner, GainKind.Level, p.Value);
                if (Registry.Classes.TryGetValue(p.LogOwner, out var c)) Registry.SetClass(p.LogOwner, c.Class, (int)p.Value, c.Sure);
                break;
            case InfoKind.AaPoint: AddGain(p.Time, p.LogOwner, GainKind.Aa, p.Value); break;
            case InfoKind.Coin:
                bool sale = p.Text is not ("split" or "corpse");
                AddGain(p.Time, p.LogOwner, sale ? GainKind.Sale : GainKind.Coin, p.Value, sale ? p.Text : "");
                break;
            case InfoKind.Xp:
                AddGain(p.Time, p.LogOwner, GainKind.Xp, p.Value);
                // The experience line can come just before or just after the kill line.
                if (_lastDead != null && Math.Abs((p.Time - _lastDead.End).TotalSeconds) <= 2) { _lastDead.XpSum += p.Value; _lastDead.XpCount++; }
                else
                {
                    _pendingXp.RemoveAll(x => (p.Time - x.Time).TotalSeconds > 2);
                    _pendingXp.Add((p.Time, p.Value));
                }
                break;
            case InfoKind.Combat when p.Event != null: Add(p.Event); break;
        }
    }

    public void Add(CombatEvent e)
    {
        var reg = Registry;
        if (e.Kind == EventKind.Heal) { AddHeal(e); return; }
        if (e.Kind == EventKind.Death) { AddDeath(e); return; }
        if (e.Kind == EventKind.Loot)
        {
            Gains.Add(new Gain { Time = e.Time, Owner = e.Source, Zone = ZoneOf(e.Source), Kind = GainKind.Loot, Value = e.Amount, Text = e.Ability });
            return;
        }
        if (e.Kind >= EventKind.Cast) { AddCast(e); return; }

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
            // Whoever it is fights on our side from here on (a raid member with no log of their own), unless the
            // user has said the name is a mob.
            if (Active(e.Target, e.Time) != null && EntityRegistry.LooksLikePlayer(e.Source)) { npc = e.Target; Registry.AddAlly(e.Source); }
            else if (Active(e.Source, e.Time) != null && EntityRegistry.LooksLikePlayer(e.Target)) { npc = e.Source; Registry.AddAlly(e.Target); }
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
            if (e.IsDamage && e.Target == npc) dead.Damage += e.Amount;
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
                enc = new Encounter { Id = _nextId++, Start = e.Time, End = e.Time, Zone = ZoneOf(e.LogOwner) };
                Encounters.Add(enc);
            }
            if (enc.Fights.Count == 0)
            {
                // The spells that started this fight were cast a moment before the first hit.
                enc.Events.AddRange(_recentCasts.Where(c => (e.Time - c.Time).TotalSeconds <= 4));
                _recentCasts.Clear();
            }
            enc.Fights.Add(fight);
            _encounterOf[fight] = enc;
        }
        if (e.IsDamage && e.Target == npc) fight.Damage += e.Amount;
        if (srcF && e.Kind is EventKind.Melee or EventKind.Miss) GuessClass(e.Source, e.Ability);
        if (e.Time > fight.End) fight.End = e.Time;
        var en = _encounterOf[fight];
        if (e.Time > en.End) en.End = e.Time;
        if (e.Time < en.Start) en.Start = e.Time;
        en.Events.Add(e);
        if (e.IsDamage && srcF) en.DamageDealt += e.Amount;
    }

    Fight? Active(string npc, DateTime t) =>
        _active.TryGetValue(npc, out var f) && !f.Dead && t - f.End <= FightTimeout ? f : null;

    /// <summary>Some attacks and songs belong to one class only, which gives a class without a /who.</summary>
    void GuessClass(string name, string ability)
    {
        string? cls = ability switch { "backstab" => "Rogue", "frenzy" => "Berserker", "flying kick" => "Monk", "song" => "Bard", _ => null };
        if (cls != null && Registry.OwnerOf(name) == null && EntityRegistry.LooksLikePlayer(name)) Registry.SetClass(name, cls, 0, sure: false);
    }

    void NoteCast(CombatEvent e)
    {
        if (Registry.OwnerOf(e.Source) == null && EntityRegistry.LooksLikePlayer(e.Source)) Registry.NoteCast(e.Source, e.Ability);
    }

    /// <summary>Works out classes again from the casts already held, after the fights came from the saved file.</summary>
    public void GuessClassesFromCasts()
    {
        foreach (var enc in Encounters)
            foreach (var e in enc.Events)
                if (e.Kind == EventKind.Cast && Registry.IsFriendly(e.Source)) NoteCast(e);
    }

    /// <summary>True while a fight is going on at <paramref name="t"/>.</summary>
    bool InCombat(Encounter enc, DateTime t) =>
        t >= enc.Start && (t <= enc.End.AddSeconds(3) || enc.Fights.Any(f => !f.Dead && t - f.End <= FightTimeout));

    /// <summary>Casts, interrupts, fizzles, resists and mez breaks: kept with the fight they happen in.</summary>
    void AddCast(CombatEvent e)
    {
        bool friendly = Registry.IsFriendly(e.Source);
        if (friendly && e.Mods == "song") GuessClass(e.Source, "song");
        if (friendly && e.Kind == EventKind.Cast) NoteCast(e);
        if (!friendly && Active(e.Source, e.Time) == null) return;
        var enc = Current;
        if (enc != null && InCombat(enc, e.Time)) { enc.Events.Add(e); return; }
        if (!friendly) return;
        _recentCasts.RemoveAll(c => (e.Time - c.Time).TotalSeconds > 4);
        _recentCasts.Add(e);
    }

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
            _lastDead = f;
            foreach (var x in _pendingXp)
                if ((e.Time - x.Time).TotalSeconds <= 2) { f.XpSum += x.Pct; f.XpCount++; }
            _pendingXp.Clear();
            if (e.Time > f.End) f.End = e.Time;
            var en = _encounterOf[f];
            if (e.Time > en.End) en.End = e.Time;
            en.Events.Add(e);
        }
    }
}
