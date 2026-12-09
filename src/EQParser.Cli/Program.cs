using System.Diagnostics;
using System.Text.RegularExpressions;
using EQParser.Core;

// eqparse selftest
// eqparse report   <logdir> [hours]   - encounters and top damage for the last N hours (default 2)
// eqparse coverage <logdir> [hours]   - combat-looking lines the parser does not understand
// eqparse session  <logdir> [hours]   - experience per zone, mob history, casts and deaths
// eqparse storetest <logdir> [hours]  - saves the fights, loads them again and compares

return args.FirstOrDefault() switch
{
    "selftest" => SelfTest(),
    "report" when args.Length >= 2 => Report(args[1], Hours(args)),
    "coverage" when args.Length >= 2 => Coverage(args[1], Hours(args)),
    "session" when args.Length >= 2 => Session(args[1], Hours(args)),
    "storetest" when args.Length >= 2 => StoreTest(args[1], Hours(args)),
    _ => Usage(),
};

static double Hours(string[] a) => a.Length >= 3 ? double.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture) : 2;

static int Usage()
{
    Console.WriteLine("eqparse selftest | report|coverage|session|storetest <logdir> [hours]");
    return 2;
}

static int SelfTest()
{
    int fails = 0;
    void Check(string owner, string msg, string expect)
    {
        var p = LineParser.ParseMessage(owner, msg);
        string got = p == null ? "null" : p.Kind == InfoKind.Combat ? p.Event!.ToString()[9..] : string.Join(" ", new[] { p.Kind.ToString(), p.Name, p.Owner, p.Text }.Where(x => x.Length > 0)) + (p.Value != 0 ? $" {p.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : "");
        if (got != expect) { fails++; Console.WriteLine($"FAIL: {msg}\n  want: {expect}\n  got:  {got}"); }
    }
    const string O = "Edgeknight";
    Check(O, "Roguefoot pierces a murkglider preystalker for 312 points of damage.",
        "Melee Roguefoot -> A murkglider preystalker 312 [pierce]");
    Check(O, "You crush a murkglider deathglider for 50 points of damage. (Critical)",
        "Melee Edgeknight -> A murkglider deathglider 50 [crush] (Critical)");
    Check(O, "Zerkaxe frenzies on a murkglider preystalker for 77 points of damage.",
        "Melee Zerkaxe -> A murkglider preystalker 77 [frenzy]");
    Check(O, "A murkglider deathglider bites YOU for 120 points of damage.",
        "Melee A murkglider deathglider -> Edgeknight 120 [bite]");
    Check(O, "Rangewalker shoots a murkglider deathglider for 400 points of damage. (Critical Double Bow Shot)",
        "Melee Rangewalker -> A murkglider deathglider 400 [shoot] (Critical Double Bow Shot)");
    Check(O, "Roguefoot tries to pierce a murkglider preystalker, but misses!",
        "Miss Roguefoot -> A murkglider preystalker 0 [pierce] Miss");
    Check(O, "You try to crush a murkglider preystalker, but miss!",
        "Miss Edgeknight -> A murkglider preystalker 0 [crush] Miss");
    Check(O, "A murkglider deathglider tries to bite YOU, but YOU riposte!",
        "Miss A murkglider deathglider -> Edgeknight 0 [bite] Riposte");
    Check(O, "Roguefoot tries to pierce a murkglider preystalker, but a murkglider preystalker parries!",
        "Miss Roguefoot -> A murkglider preystalker 0 [pierce] Parry");
    Check(O, "Zerkaxe hit a murkglider preystalker for 900 points of chromatic damage by Leopard Maw.",
        "Spell Zerkaxe -> A murkglider preystalker 900 [Leopard Maw]");
    Check(O, "You hit a murkglider deathglider for 1500 points of magic damage by Touch of Innoruuk. (Critical)",
        "Spell Edgeknight -> A murkglider deathglider 1500 [Touch of Innoruuk] (Critical)");
    Check(O, "A murkglider deathglider has taken 300 damage from your Bond of Inruku.",
        "Dot Edgeknight -> A murkglider deathglider 300 [Bond of Inruku]");
    Check(O, "A murkglider preystalker has taken 250 damage from Drifting Death by Rangewalker. (Critical)",
        "Dot Rangewalker -> A murkglider preystalker 250 [Drifting Death] (Critical)");
    Check(O, "You have taken 80 damage from Gloom Toxin by a murkglider deathglider.",
        "Dot A murkglider deathglider -> Edgeknight 80 [Gloom Toxin]");
    Check(O, "A murkglider deathglider is tormented by YOUR frost for 40 points of non-melee damage.",
        "DamageShield Edgeknight -> A murkglider deathglider 40 [frost]");
    Check(O, "A murkglider deathglider is pierced by Rangewalker's thorns for 30 points of non-melee damage.",
        "DamageShield Rangewalker -> A murkglider deathglider 30 [thorns]");
    Check(O, "YOU are pierced by a centaur charger's thorns for 12 points of non-melee damage!",
        "DamageShield A centaur charger -> Edgeknight 12 [thorns]");
    Check(O, "Edgeknight healed itself for 200 (500) hit points by Bond of Inruku.",
        "Heal Edgeknight -> Edgeknight 200 (500) [Bond of Inruku]");
    Check(O, "Shamanka healed you over time for 900 (1000) hit points by Breath of Trushar.",
        "Heal Shamanka -> Edgeknight 900 (1000) [Breath of Trushar]");
    Check(O, "Shamanka`s ward healed Gekab for 100 (150) hit points by Ancient Restoration VI.",
        "Heal Shamanka`s ward -> Gekab 100 (150) [Ancient Restoration VI]");
    Check(O, "Shamanka`s pet bites a murkglider preystalker for 60 points of damage.",
        "Melee Shamanka`s pet -> A murkglider preystalker 60 [bite]");
    Check(O, "You have slain a murkglider preystalker!", "Death Edgeknight -> A murkglider preystalker 0 []");
    Check(O, "A murkglider deathglider was slain by Roguefoot!", "Death Roguefoot -> A murkglider deathglider 0 []");
    Check(O, "Gekab told you, 'Attacking a murkglider deathglider Master.'", "PetOwner Gekab Edgeknight");
    Check(O, "You have entered Karnor's Castle.", "Zone Karnor's Castle");
    Check(O, "You have entered a safe area.", "null");
    Check(O, "You have entered an area where Bind Affinity is allowed.", "null");
    Check(O, "You begin casting Touch of Innoruuk.", "Cast Edgeknight ->  0 [Touch of Innoruuk]");
    Check(O, "Balladeer begins singing Lullaby of Morell.", "Cast Balladeer ->  0 [Lullaby of Morell] (song)");
    Check(O, "Roguefoot activates Duelist Discipline.", "Cast Roguefoot ->  0 [Duelist Discipline] (disc)");
    Check(O, "Your Drain Soul spell is interrupted.", "Interrupt Edgeknight ->  0 [Drain Soul]");
    Check(O, "Shamanka's Spirit of the Leopard spell is interrupted.", "Interrupt Shamanka ->  0 [Spirit of the Leopard]");
    Check(O, "Rangewalker's Swarm of Pain spell fizzles!", "Fizzle Rangewalker ->  0 [Swarm of Pain]");
    Check(O, "A brann militis resisted your Flame of the Efreeti!", "Resist Edgeknight -> A brann militis 0 [Flame of the Efreeti]");
    Check(O, "A grimling bloodguard has been awakened by Edgeknight.", "Awaken Edgeknight -> A grimling bloodguard 0 []");
    Check(O, "You gain party experience! (1.185%)", "Xp 1.185");
    Check(O, "You gain experience! (0.5%)", "Xp 0.5");
    Check(O, "You have gained a level! Welcome to level 47!", "Level 47");
    Check(O, "--You have looted a Blue Diamond from a murkglider preystalker's corpse.--",
        "Loot Edgeknight -> A murkglider preystalker 1 [Blue Diamond]");
    Check(O, "--Roguefoot has looted 3 Bone Chips from a decayed soldier's corpse.--",
        "Loot Roguefoot -> A decayed soldier 3 [Bone Chips]");
    Check(O, "You receive 3 platinum, 2 gold, 5 silver and 1 copper as your split.", "Coin split 3251");
    Check(O, "You receive 7 gold as your split.", "Coin split 700");
    Check(O, "You receive 12 platinum 4 gold 1 silver from Yenny Werlikanin for the Blue Diamond(s).", "Coin Blue Diamond 12410");
    Check(O, "[46 Shadow Knight] Edgeknight (Dark Elf) <Guild> ZONE: karnor", "Who Edgeknight Shadow Knight 46");
    Check(O, " AFK [65 Grave Lord (Shadow Knight)] Edgeknight (Dark Elf)", "Who Edgeknight Shadow Knight 65");
    Check(O, "Balladeer tells the group, 'he begins casting Gate.'", "null");

    if (!LineParser.TryParseTimestamp("[Mon Dec 07 21:10:28 2026] x", out var ts) || ts != new DateTime(2026, 12, 7, 21, 10, 28))
    { fails++; Console.WriteLine($"FAIL: timestamp parsed as {ts}"); }

    // Merger: the same hit from two logs is one hit; two identical hits from one log stay two.
    var m = new LogMerger();
    var t0 = new DateTime(2026, 12, 7, 21, 0, 0);
    CombatEvent Hit(string log, int s) => new() { Kind = EventKind.Melee, Source = "A", Target = "B", Amount = 5, Ability = "hit", Time = t0.AddSeconds(s), LogOwner = log };
    int kept = new[] { Hit("x", 0), Hit("y", 1), Hit("x", 0), Hit("y", 0), Hit("z", 4) }.Count(e => m.Add(e) != null);
    if (kept != 3) { fails++; Console.WriteLine($"FAIL: merger kept {kept}, want 3"); }

    // Store: what is saved comes back the same.
    var tr = new FightTracker();
    tr.Registry.AddPlayer("Edgeknight");
    void Feed(int sec, string msg)
    {
        var p = LineParser.ParseMessage(O, msg)!;
        p.Time = t0.AddSeconds(sec); p.LogOwner = O;
        if (p.Event != null) { p.Event.Time = p.Time; p.Event.LogOwner = O; }
        tr.Add(p);
    }
    Feed(0, "You have entered Karnor's Castle.");
    Feed(8, "You begin casting Touch of Innoruuk.");
    Feed(10, "You hit a drolvarg guardian for 1500 points of magic damage by Touch of Innoruuk. (Critical)");
    Feed(12, "A drolvarg guardian bites YOU for 120 points of damage.");
    Feed(14, "You have slain a drolvarg guardian!");
    Feed(14, "You gain party experience! (1.25%)");
    Feed(15, "--You have looted a Ruby from a drolvarg guardian's corpse.--");
    var file = Path.Combine(Path.GetTempPath(), $"eqparser-selftest-{Environment.ProcessId}.bin");
    new FightStore { CoveredFrom = t0 }.Save(file, tr);
    var back = new FightTracker();
    var store = FightStore.Load(file, back);
    File.Delete(file);
    string Dump(FightTracker x) => string.Join("|", x.Encounters.SelectMany(e => e.Events.Select(v => v.ToString()).Append($"{e.Zone} {e.Fights[0].Damage} {e.Fights[0].XpSum} {e.Fights[0].Dead}")))
        + "|" + string.Join("|", x.Gains.Select(g => $"{g.Kind} {g.Owner} {g.Zone} {g.Value} {g.Text}"));
    if (store == null || store.CoveredFrom != t0 || Dump(back) != Dump(tr) || tr.Encounters.Count != 1 || tr.Encounters[0].Events.Count != 4)
    { fails++; Console.WriteLine($"FAIL: store round trip\n  saved:  {Dump(tr)}\n  loaded: {Dump(back)}"); }
    var mobs = MobHistory.Build(tr.Encounters, DateTime.MinValue);
    if (mobs.Count != 1 || mobs[0].Kills != 1 || mobs[0].AvgXp != 1.25 || mobs[0].AvgDamage != 1500)
    { fails++; Console.WriteLine("FAIL: mob history"); }
    var zones = Progress.Build(tr.Gains, DateTime.MinValue);
    if (zones.Count != 1 || zones[0].Zone != "Karnor's Castle" || zones[0].Kills != 1 || zones[0].Items != 1)
    { fails++; Console.WriteLine("FAIL: progress"); }

    // Class from the spell file: field 2 is the name, fields 37-52 the level per class (255 = cannot cast).
    static string SpellLine(string name, params int[] classes) =>
        $"1^{name}^" + string.Concat(Enumerable.Repeat("0^", 34)) +
        string.Concat(Enumerable.Range(0, 16).Select(i => (classes.Contains(i) ? "40" : "255") + "^")) + "0^";
    var sc = new SpellClasses();
    sc.AddLine(SpellLine("Flame Lick", 3, 5));          // ranger and druid
    sc.AddLine(SpellLine("Snare", 3, 5));
    sc.AddLine(SpellLine("Call of Sky", 3));            // ranger only
    sc.AddLine(SpellLine("Spirit of Wolf", 3, 5, 9, 14));
    sc.AddLine(SpellLine("Complete Heal", 1));          // a clicked item: one cleric vote
    var cr = new EntityRegistry { Spells = sc };
    cr.NoteCast("Tester", "Flame Lick"); cr.NoteCast("Tester", "Snare"); cr.NoteCast("Tester", "Spirit of Wolf");
    string tied = cr.ClassOf("Tester");
    cr.NoteCast("Tester", "Complete Heal"); cr.NoteCast("Tester", "Snare"); cr.NoteCast("Tester", "Call of Sky");
    if (tied != "" || cr.ClassOf("Tester") != "Ranger") { fails++; Console.WriteLine($"FAIL: class from spells '{tied}' '{cr.ClassOf("Tester")}'"); }
    cr.SetClass("Tester", "Druid", 50, sure: true); cr.NoteCast("Tester", "Call of Sky");
    if (cr.ClassOf("Tester") != "50 Druid") { fails++; Console.WriteLine("FAIL: /who must win over the spell guess"); }

    // Hidden names: class instead of name, numbered when two share a class, pets after their owner.
    var mr = new EntityRegistry();
    mr.AddPlayer("Aaa"); mr.AddPlayer("Bbb"); mr.AddPlayer("Ccc"); mr.AddPlayer("Ddd"); mr.AddPet("Jobober", "Aaa");
    mr.SetClass("Aaa", "Shaman", 0, true); mr.SetClass("Bbb", "Rogue", 0, true); mr.SetClass("Ccc", "Rogue", 0, true);
    var nm = new NameMask(mr);
    string masked = string.Join("|", new[] { "Aaa", "Bbb", "Ccc", "Ddd", "Jobober", "Aaa`s pet", "a murkglider" }.Select(nm.Of));
    if (masked != "Shaman|Rogue 1|Rogue 2|Player 1|Shaman's pet|Shaman's pet|a murkglider") { fails++; Console.WriteLine("FAIL: name mask " + masked); }

    // Active time, special hits, raid members, buff bars, groups, corrections and trends on one small fight.
    var sp = new SpellClasses();
    sp.AddLine("1^Hawk Eye^" + string.Concat(Enumerable.Repeat("0^", 9)) + "11^20^" + string.Concat(Enumerable.Repeat("0^", 40)));
    if (sp.DurationOf("Hawk Eye") != 120) { fails++; Console.WriteLine($"FAIL: spell duration {sp.DurationOf("Hawk Eye")}"); }
    var t2 = new FightTracker();
    t2.Registry.AddPlayer(O);
    t2.Registry.Spells = sp;
    void Feed2(int sec, string msg)
    {
        var p = LineParser.ParseMessage(O, msg)!;
        p.Time = t0.AddSeconds(sec); p.LogOwner = O;
        if (p.Event != null) { p.Event.Time = p.Time; p.Event.LogOwner = O; }
        t2.Add(p);
    }
    Feed2(0, "You shoot a murkglider for 100 points of damage. (Critical Double Bow Shot)");
    Feed2(5, "You shoot a murkglider for 100 points of damage. (Double Bow Shot)");
    Feed2(20, "You slash a murkglider for 50 points of damage. (Flurry)");
    Feed2(21, "Bobby pierces a murkglider for 70 points of damage.");
    Feed2(22, "A murkglider hits Bobby for 30 points of damage.");
    Feed2(23, "You begin casting Hawk Eye.");
    Feed2(24, "You have slain a murkglider!");
    var rep = Stats.Build(t2.Encounters, t2.Registry, true);
    var me = rep.Damage.FirstOrDefault(a => a.Name == O);
    string got = $"{me?.ActiveSeconds} | {me?.Abilities.FirstOrDefault(a => a.Name == "Shoot")?.SpecialsText} | "
        + $"{string.Join(",", rep.Damage.Select(a => a.Name))} | {string.Join(",", rep.Taken.Select(a => $"{a.Name} {a.Total}"))} | "
        + string.Join(",", rep.Buffs.Select(b => $"{b.Caster} {b.Spell} {b.Start}-{b.End}"));
    string want = $"7 | Double Bow Shot 2 | {O},Bobby | Bobby 30 | {O} Hawk Eye 23-25";
    if (got != want) { fails++; Console.WriteLine($"FAIL: report extras got [{got}] want [{want}]"); }
    var trend = Trends.Build(t2.Encounters, t2.Registry, true);
    if (trend.Count != 1 || trend[0].Dps[O] != 10 || trend[0].Dps["Bobby"] != 70 / 25.0) { fails++; Console.WriteLine("FAIL: trends"); }
    t2.Registry.SetIdentity("Bobby", new Identity { Group = "2", Class = "Rogue" });
    var grouped = Stats.Build(t2.Encounters, t2.Registry, true, null, byGroup: true);
    if (grouped.Damage.FirstOrDefault(a => a.Name == "Group: 2")?.Total != 70 || t2.Registry.ClassOf("Bobby") != "Rogue")
    { fails++; Console.WriteLine("FAIL: group view or class correction"); }
    t2.Registry.SetIdentity("Bobby", new Identity { Type = IdentityType.Mob });
    if (t2.Registry.IsFriendly("Bobby")) { fails++; Console.WriteLine("FAIL: a name corrected to Mob must not be friendly"); }
    t2.Registry.SetIdentity("Bobby", new Identity());
    if (!t2.Registry.IsFriendly("Bobby") || t2.Registry.Identities.Count != 0) { fails++; Console.WriteLine("FAIL: clearing a correction"); }

    Console.WriteLine(fails == 0 ? "selftest: all passed" : $"selftest: {fails} failed");
    return fails == 0 ? 0 : 1;
}

static int Report(string dir, double hours)
{
    var sw = Stopwatch.StartNew();
    using var s = new LogSession(dir, DateTime.Now.AddHours(-hours));
    var done = new ManualResetEventSlim();
    s.Changed += () => { if (s.Live) done.Set(); };
    s.Start();
    done.Wait();
    Console.WriteLine($"{s.LogCount} logs, {s.LinesParsed:N0} lines, {s.Merger.Duplicates:N0} duplicates removed, {sw.Elapsed.TotalSeconds:F1}s");
    lock (s.Tracker.SyncRoot)
    {
        var reg = s.Tracker.Registry;
        Console.WriteLine("Pets: " + string.Join(", ", reg.Pets.Select(kv => $"{kv.Key}->{kv.Value}")));
        Console.WriteLine($"{s.Tracker.Encounters.Count} encounters");
        foreach (var enc in s.Tracker.Encounters.TakeLast(5))
        {
            var r = Stats.Build([enc], reg, combinePets: true);
            Console.WriteLine($"\n#{enc.Id} {enc.Start:ddd HH:mm:ss} {r.Seconds}s  {enc.Title}  [{enc.Zone}]");
            Console.WriteLine($"  dealt {r.TotalDamage:N0} ({r.TotalDamage / (double)r.Seconds:N0}/s)  taken {r.TotalTaken:N0}  healed {r.TotalHealing:N0}");
            foreach (var a in r.Damage)
                Console.WriteLine($"  {a.Name,-18} {a.Total,9:N0} {a.PerSecond,7:N0}/s {a.Pct,5:F1}%  hit {a.HitPct,3:F0}% crit {a.CritPct,3:F0}%  top: {string.Join(", ", a.Abilities.Take(3).Select(x => $"{x.Name} {x.Total:N0}"))}");
            foreach (var a in r.Taken)
                Console.WriteLine($"  taken by {a.Name,-12} {a.Total,9:N0}  avoided {string.Join(" ", a.Avoided.Select(kv => $"{kv.Key}:{kv.Value}"))}");
            foreach (var d in r.Deaths) Console.WriteLine($"  +{d.Second}s {d.Name} slain by {d.KilledBy}");
        }
    }
    return 0;
}

static int Coverage(string dir, double hours)
{
    var since = DateTime.Now.AddHours(-hours);
    var looksCombat = new Regex(@"damage|, but |healed|slain|died\.", RegexOptions.Compiled);
    var unknown = new Dictionary<string, int>();
    long combatLike = 0, parsed = 0;
    foreach (var path in Directory.EnumerateFiles(dir, "eqlog_*.txt").Where(LogTailer.IsLogFile))
    {
        if (File.GetLastWriteTime(path) < since) continue;
        var t = new LogTailer(path);
        t.SeekTo(since);
        t.ReadNew(line =>
        {
            if (line.Length < 28 || !looksCombat.IsMatch(line)) return;
            combatLike++;
            if (LineParser.Parse(t.Owner, line) != null) { parsed++; return; }
            var shape = Regex.Replace(line[27..], @"\d+", "N");
            unknown[shape] = unknown.GetValueOrDefault(shape) + 1;
        });
    }
    Console.WriteLine($"combat-looking lines: {combatLike:N0}, parsed: {parsed:N0} ({100.0 * parsed / Math.Max(1, combatLike):F2}%)");
    Console.WriteLine("Most common unparsed shapes:");
    foreach (var (shape, n) in unknown.OrderByDescending(kv => kv.Value).Take(40))
        Console.WriteLine($"{n,7}  {shape}");
    return 0;
}

static LogSession Load(string dir, double hours, string? store = null)
{
    var s = new LogSession(dir, DateTime.Now.AddHours(-hours)) { StorePath = store };
    var done = new ManualResetEventSlim();
    s.Changed += () => { if (s.Live || s.Status.StartsWith("Error")) done.Set(); };
    s.Start();
    done.Wait();
    return s;
}

static int Session(string dir, double hours)
{
    using var s = Load(dir, hours);
    var since = DateTime.Now.AddHours(-hours);
    lock (s.Tracker.SyncRoot)
    {
        var reg = s.Tracker.Registry;
        Console.WriteLine("Classes: " + string.Join(", ", reg.Classes.Select(kv => $"{kv.Key}={reg.ClassOf(kv.Key)}")));
        Console.WriteLine("\nZones:");
        foreach (var z in Progress.Build(s.Tracker.Gains, since))
        {
            Console.WriteLine($"  {z.Zone,-28} {z.ActiveText}  kills {z.Kills,4} ({z.KillsPerHour:F0}/h)  xp {z.XpPerHour:F1}%/h  levels {z.Levels}  aa {z.Aa}  plat {z.Plat:F1} ({z.PlatPerHour:F1}/h)  sold {z.Sold:F1}  items {z.Items}");
            foreach (var c in z.Characters)
                Console.WriteLine($"      {c.Name,-18} xp {c.Xp,7:F1}%  {c.XpPerHour,5:F1}%/h  kills {c.Kills,4}  plat {c.Plat:F1}  items {c.Items}");
            Console.WriteLine("      loot: " + string.Join(", ", z.Loot.Take(6).Select(l => $"{l.Item} x{l.Count}")));
        }
        Console.WriteLine("\nMobs:");
        foreach (var m in MobHistory.Build(s.Tracker.Encounters, since).Take(12))
            Console.WriteLine($"  {m.Name,-30} {m.Zone,-18} kills {m.Kills,4}/{m.Fights,-4} avg {m.AvgSeconds,5:F1}s ({m.Fastest}-{m.Slowest})  hp~{m.AvgDamage,7:N0}  dps {m.AvgDps,5:N0}  xp {m.AvgXp:F2}%  {m.XpPerMinute:F2}%/min");
        var all = Stats.Build(s.Tracker.Encounters.Where(e => e.DamageDealt > 0).ToList(), reg, true);
        Console.WriteLine("\nCasts:");
        foreach (var c in all.Casters.Take(10))
            Console.WriteLine($"  {c.Name,-26} casts {c.Casts,5}  int {c.Interrupted,4}  fizz {c.Fizzled,3}  resist {c.Resisted,3}  mez broken {c.MezBroken,3}  top: {string.Join(", ", c.Spells.Take(4).Select(x => $"{x.Name} {x.Casts}"))}");
        Console.WriteLine($"\nDeaths: {all.DeathInfos.Count}");
        foreach (var d in all.DeathInfos.TakeLast(3))
        {
            Console.WriteLine($"  {d.Time:ddd HH:mm:ss} {d.Name} ({d.Class}) by {d.KilledBy} in {d.Fight}: took {d.Taken:N0}, healed {d.Healed:N0}, biggest {d.BiggestHit:N0}");
            foreach (var l in d.Lines.Take(5)) Console.WriteLine($"      {l.When,5} {l.Who}: {l.What} {l.Amount:N0}");
        }
        Console.WriteLine($"\nTaken timeline peak: {(all.TakenTimeline.Length > 0 ? all.TakenTimeline.Max() : 0):N0}/s, cast marks: {all.CastMarks.Count:N0}");
    }
    return 0;
}

static int StoreTest(string dir, double hours)
{
    var file = Path.Combine(Path.GetTempPath(), $"eqparser-storetest-{Environment.ProcessId}.bin");
    try
    {
        var sw = Stopwatch.StartNew();
        int encs, events, gains;
        long dmg;
        using (var a = Load(dir, hours, file))
        {
            lock (a.Tracker.SyncRoot)
            {
                encs = a.Tracker.Encounters.Count; events = a.Tracker.Encounters.Sum(e => e.Events.Count);
                gains = a.Tracker.Gains.Count; dmg = a.Tracker.Encounters.Sum(e => e.DamageDealt);
            }
            Console.WriteLine($"first read:  {sw.Elapsed.TotalSeconds:F1}s  {a.LinesParsed:N0} lines  resumed={a.Resumed}  {encs} encounters, {events:N0} events, {gains:N0} gains, {dmg:N0} damage");
        }
        Console.WriteLine($"store file:  {new FileInfo(file).Length / 1048576.0:F1} MB");
        sw.Restart();
        using var b = Load(dir, hours, file);
        lock (b.Tracker.SyncRoot)
        {
            int encs2 = b.Tracker.Encounters.Count, events2 = b.Tracker.Encounters.Sum(e => e.Events.Count);
            long dmg2 = b.Tracker.Encounters.Sum(e => e.DamageDealt);
            Console.WriteLine($"second read: {sw.Elapsed.TotalSeconds:F1}s  {b.LinesParsed:N0} lines  resumed={b.Resumed}  {encs2} encounters, {events2:N0} events, {b.Tracker.Gains.Count:N0} gains, {dmg2:N0} damage");
            // The game may have written more between the two reads, so the second can only be equal or larger.
            bool ok = b.Resumed && encs2 >= encs && events2 >= events && dmg2 >= dmg;
            Console.WriteLine(ok ? "storetest: passed" : "storetest: FAILED");
            return ok ? 0 : 1;
        }
    }
    finally { File.Delete(file); }
}
