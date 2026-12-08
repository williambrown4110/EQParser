using System.Diagnostics;
using System.Text.RegularExpressions;
using EQParser.Core;

// eqparse selftest
// eqparse report   <logdir> [hours]   - encounters and top damage for the last N hours (default 2)
// eqparse coverage <logdir> [hours]   - combat-looking lines the parser does not understand

return args.FirstOrDefault() switch
{
    "selftest" => SelfTest(),
    "report" when args.Length >= 2 => Report(args[1], Hours(args)),
    "coverage" when args.Length >= 2 => Coverage(args[1], Hours(args)),
    _ => Usage(),
};

static double Hours(string[] a) => a.Length >= 3 ? double.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture) : 2;

static int Usage()
{
    Console.WriteLine("eqparse selftest | report <logdir> [hours] | coverage <logdir> [hours]");
    return 2;
}

static int SelfTest()
{
    int fails = 0;
    void Check(string owner, string msg, string expect)
    {
        var p = LineParser.ParseMessage(owner, msg);
        string got = p == null ? "null" : p.Kind == InfoKind.Combat ? p.Event!.ToString()[9..] : $"{p.Kind} {p.Name} {p.Owner}".Trim();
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
    Check(O, "You begin casting Touch of Innoruuk.", "null");

    if (!LineParser.TryParseTimestamp("[Mon Dec 07 21:10:28 2026] x", out var ts) || ts != new DateTime(2026, 12, 7, 21, 10, 28))
    { fails++; Console.WriteLine($"FAIL: timestamp parsed as {ts}"); }

    // Merger: the same hit from two logs is one hit; two identical hits from one log stay two.
    var m = new LogMerger();
    var t0 = new DateTime(2026, 12, 7, 21, 0, 0);
    CombatEvent Hit(string log, int s) => new() { Kind = EventKind.Melee, Source = "A", Target = "B", Amount = 5, Ability = "hit", Time = t0.AddSeconds(s), LogOwner = log };
    int kept = new[] { Hit("x", 0), Hit("y", 1), Hit("x", 0), Hit("y", 0), Hit("z", 4) }.Count(e => m.Add(e) != null);
    if (kept != 3) { fails++; Console.WriteLine($"FAIL: merger kept {kept}, want 3"); }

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
    Console.WriteLine($"{s.Logs.Count} logs, {s.LinesParsed:N0} lines, {s.Merger.Duplicates:N0} duplicates removed, {sw.Elapsed.TotalSeconds:F1}s");
    lock (s.Tracker.SyncRoot)
    {
        var reg = s.Tracker.Registry;
        Console.WriteLine("Pets: " + string.Join(", ", reg.Pets.Select(kv => $"{kv.Key}->{kv.Value}")));
        Console.WriteLine($"{s.Tracker.Encounters.Count} encounters");
        foreach (var enc in s.Tracker.Encounters.TakeLast(5))
        {
            var r = Stats.Build(enc, enc.Events, reg, combinePets: true);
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
