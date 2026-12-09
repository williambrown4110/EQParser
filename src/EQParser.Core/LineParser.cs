using System.Text.RegularExpressions;

namespace EQParser.Core;

/// <summary>
/// Turns one EverQuest log line into a <see cref="ParsedLine"/>. Stateless and thread-safe.
/// </summary>
public static class LineParser
{
    const RegexOptions Opt = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    // Third-person and first-person forms. Multi-word verbs first so they win the alternation.
    static readonly string[] Verbs =
    [
        "frenzies on", "frenzy on", "tail rakes", "tail rake", "round kicks", "round kick", "flying kicks", "flying kick",
        "hits", "hit", "slashes", "slash", "pierces", "pierce", "crushes", "crush", "bashes", "bash",
        "kicks", "kick", "backstabs", "backstab", "bites", "bite", "claws", "claw", "punches", "punch",
        "strikes", "strike", "shoots", "shoot", "slices", "slice", "gores", "gore", "stings", "sting",
        "mauls", "maul", "smashes", "smash", "rends", "rend", "slams", "slam", "sweeps", "sweep",
        "stabs", "stab", "bludgeons", "bludgeon", "chomps", "chomp", "smites", "smite", "rakes", "rake",
        "burns", "burn", "learns",
    ];
    static readonly string VerbAlt = string.Join("|", Verbs.Select(Regex.Escape));
    const string ModsTail = @"(?: \((?<mods>[^)]*)\))?$";

    static readonly Regex Spell = new(
        @"^(?<src>.+?) hit (?<tgt>.+?) for (?<amt>\d+) points? of (?<type>[a-z]+) damage by (?<spell>.+?)\." + ModsTail, Opt);
    static readonly Regex Melee = new(
        @"^(?<src>.+?) (?<verb>" + VerbAlt + @") (?<tgt>.+?) for (?<amt>\d+) points? of damage\." + ModsTail, Opt);
    static readonly Regex Miss = new(
        @"^(?<src>.+?) (?:tries|try) to (?<verb>" + VerbAlt + @") (?<tgt>.+?), but (?<rest>.+?)!" + ModsTail, Opt);
    static readonly Regex Dot = new(
        @"^(?<tgt>.+?) (?:has|have) taken (?<amt>\d+) damage (?:from (?:your (?<yspell>.+?)|(?<spell>.+?) by (?<src>.+?)|(?<fspell>.+?))|by (?<bspell>.+?))\." + ModsTail, Opt);
    static readonly Regex HealedBy = new(
        @"^(?<tgt>.+?) (?:has|have) been healed for (?<amt>\d+)(?: \((?<full>\d+)\))? hit points?(?: by (?<spell>.+?))?\." + ModsTail, Opt);

    /// <summary>Source name used when the log does not say who did it.</summary>
    public const string Unknown = "Unknown";
    static readonly Regex Shield = new(
        @"^(?<tgt>.+?) (?:is|are) (?<verb>[a-z]+) by (?:YOUR|(?<src>.+?)['`]s) (?<ds>[a-z ]+?) for (?<amt>\d+) points? of non-melee damage[.!]$", Opt);
    static readonly Regex OldShield = new(
        @"^(?<tgt>.+?) (?:was|were) hit by non-melee for (?<amt>\d+)(?: points? of)? damage\.$", Opt);
    static readonly Regex Heal = new(
        @"^(?<src>.+?) healed (?<tgt>.+?)(?<hot> over time)? for (?<amt>\d+)(?: \((?<full>\d+)\))? hit points?(?: by (?<spell>.+?))?\." + ModsTail, Opt);
    static readonly Regex YouSlew = new(@"^You have slain (?<tgt>.+?)!$", Opt);
    static readonly Regex Slain = new(@"^(?<tgt>.+?) (?:was|has been|have been) slain by (?<src>.+?)!$", Opt);
    static readonly Regex Died = new(@"^(?<tgt>.+?) died\.$", Opt);
    static readonly Regex PetTold = new(@"^(?<pet>[A-Z][a-z]+) told you, '.*Master\.?'$", Opt);
    static readonly Regex PetLeader = new(@"^(?<pet>[A-Z][a-z]+) says,? '?My leader is (?<owner>[A-Z][a-z]+)\.'?$", Opt);
    /// <summary>Zone names start with a capital; "a safe area", "an area where ..." and the like are notices, not zones.</summary>
    public static bool IsZoneName(string name) => name.Length > 0 && (char.IsUpper(name[0]) || char.IsDigit(name[0]));

    static readonly Regex Zone = new(@"^You have entered (?<zone>.+?)\.$", Opt);
    static readonly Regex Cast = new(@"^(?<src>.+?) begins? (?<how>casting|singing|to cast|to sing) (?<spell>.+?)\.$", Opt);
    static readonly Regex Activate = new(@"^(?<src>.+?) activates? (?<spell>.+?)\.$", Opt);
    static readonly Regex Stopped = new(@"^(?:Your|(?<src>.+?)['`]s) (?<spell>.+?) spell (?<what>is interrupted\.|fizzles!)$", Opt);
    static readonly Regex Resisted = new(@"^(?<tgt>.+?) resisted your (?<spell>.+?)!$", Opt);
    static readonly Regex Awakened = new(@"^(?<tgt>.+?) has been awakened by (?<src>.+?)\.$", Opt);
    static readonly Regex Xp = new(@"^You gain(?:ed)? (?:party |raid )?experience[^(]*\((?<pct>\d+(?:\.\d+)?)%\)$", Opt);
    static readonly Regex Level = new(@"^You have gained a level! Welcome to level (?<lvl>\d+)!$", Opt);
    static readonly Regex AaPoint = new(@"^You have gained (?:an|(?<n>\d+)) ability points?!", Opt);
    static readonly Regex Loot = new(
        @"^--(?<who>You|[A-Z][a-z]+) (?:have|has) looted (?<item>.+?) from (?<corpse>.+?)['`]s corpse\.--$", Opt);
    static readonly Regex Coin = new(
        @"^You receive (?<coin>\d+ [a-z]+(?:,? (?:and )?\d+ [a-z]+)*) (?:as your split|from the corpse|from (?<npc>.+?) for the (?<item>.+?)\(s\))\.$", Opt);
    static readonly Regex CoinPart = new(@"(?<n>\d+) (?<unit>platinum|gold|silver|copper)", Opt);
    static readonly Regex Who = new(
        @"^(?: ?AFK +)?\[(?<lvl>\d+) (?<title>[^\]()]+?)(?: \((?<class>[^)]+)\))?\] (?<name>[A-Z][a-z]+)\b", Opt);

    static readonly Dictionary<string, string> VerbBase = BuildVerbBase();

    static Dictionary<string, string> BuildVerbBase()
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var v in Verbs)
        {
            var w = v.EndsWith(" on") ? v[..^3] : v;
            string b;
            if (w.EndsWith("ies")) b = w[..^3] + "y";
            else if (w.EndsWith("ches") || w.EndsWith("shes")) b = w[..^2];
            else if (w.EndsWith('s') && !w.EndsWith("ss")) b = w[..^1];
            else b = w;
            d[v] = b;
        }
        return d;
    }

    static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    /// <summary>Parses "[Mon Dec 07 21:10:28 2026] " at the start of a line. Message starts at index 27.</summary>
    public static bool TryParseTimestamp(string line, out DateTime time)
    {
        time = default;
        if (line.Length < 27 || line[0] != '[' || line[25] != ']') return false;
        int mon = Array.IndexOf(Months, line.Substring(5, 3)) + 1;
        if (mon == 0) return false;
        if (!TwoDigits(line, 9, out int day) || !TwoDigits(line, 12, out int h) || !TwoDigits(line, 15, out int m)
            || !TwoDigits(line, 18, out int s) || !TwoDigits(line, 21, out int y1) || !TwoDigits(line, 23, out int y2))
            return false;
        try { time = new DateTime(y1 * 100 + y2, mon, day, h, m, s); return true; }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    static bool TwoDigits(string s, int i, out int v)
    {
        char a = s[i] == ' ' ? '0' : s[i], b = s[i + 1];   // day can be space-padded
        v = (a - '0') * 10 + (b - '0');
        return a is >= '0' and <= '9' && b is >= '0' and <= '9';
    }

    /// <summary>Cheap test before running any regex: most log lines are not combat.</summary>
    static bool MightMatter(string msg) =>
        msg.Contains(" damage", StringComparison.Ordinal) || msg.Contains(", but ", StringComparison.Ordinal)
        || msg.Contains(" healed ", StringComparison.Ordinal) || msg.Contains(" slain", StringComparison.Ordinal)
        || msg.EndsWith(" died.", StringComparison.Ordinal) || msg.Contains(" told you, ", StringComparison.Ordinal)
        || msg.Contains("My leader is", StringComparison.Ordinal) || msg.StartsWith("You have entered ", StringComparison.Ordinal)
        || MightBeInfo(msg);

    /// <summary>Casts, experience, loot, coin and /who lines. Chat (which has , ') is never one of these.</summary>
    static bool MightBeInfo(string msg) =>
        (msg.Contains(" begin", StringComparison.Ordinal) || msg.Contains(" activate", StringComparison.Ordinal)
         || msg.Contains(" spell ", StringComparison.Ordinal) || msg.Contains(" resisted your ", StringComparison.Ordinal)
         || msg.Contains(" awakened by ", StringComparison.Ordinal) || msg.Contains(" experience", StringComparison.Ordinal)
         || msg.Contains(" looted ", StringComparison.Ordinal) || msg.StartsWith("You receive ", StringComparison.Ordinal)
         || msg.StartsWith("You have gained ", StringComparison.Ordinal) || msg.StartsWith('[') || msg.StartsWith(" AFK", StringComparison.Ordinal)
         || msg.StartsWith("AFK", StringComparison.Ordinal))
        && !msg.Contains(", '", StringComparison.Ordinal);

    public static ParsedLine? Parse(string owner, string line)
    {
        if (!TryParseTimestamp(line, out var t)) return null;
        var msg = line.Length > 27 ? line[27..].TrimEnd('\r', '\n', ' ') : "";
        if (!MightMatter(msg)) return null;
        var p = ParseMessage(owner, msg);
        if (p == null) return null;
        p.Time = t;
        p.LogOwner = owner;
        if (p.Event != null) { p.Event.Time = t; p.Event.LogOwner = owner; }
        return p;
    }

    /// <summary>Parses the text after the timestamp.</summary>
    public static ParsedLine? ParseMessage(string owner, string msg)
    {
        Match m;
        if ((m = Spell.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.Spell, Source = Name(m.Groups["src"].Value, owner), Target = Name(m.Groups["tgt"].Value, owner),
                Amount = long.Parse(m.Groups["amt"].Value), DamageType = m.Groups["type"].Value,
                Ability = m.Groups["spell"].Value, Mods = m.Groups["mods"].Value,
            });
        if ((m = Melee.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.Melee, Source = Name(m.Groups["src"].Value, owner), Target = Name(m.Groups["tgt"].Value, owner),
                Amount = long.Parse(m.Groups["amt"].Value), Ability = VerbBase[m.Groups["verb"].Value], Mods = m.Groups["mods"].Value,
            });
        if ((m = Miss.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.Miss, Source = Name(m.Groups["src"].Value, owner), Target = Name(m.Groups["tgt"].Value, owner),
                Ability = VerbBase[m.Groups["verb"].Value], Miss = MissReason(m.Groups["rest"].Value), Mods = m.Groups["mods"].Value,
            });
        if ((m = Dot.Match(msg)).Success)
        {
            bool yours = m.Groups["yspell"].Success, named = m.Groups["src"].Success;
            return Combat(new CombatEvent
            {
                Kind = EventKind.Dot, Target = Name(m.Groups["tgt"].Value, owner),
                Source = yours ? owner : named ? Name(m.Groups["src"].Value, owner) : Unknown,
                Ability = yours ? m.Groups["yspell"].Value : named ? m.Groups["spell"].Value
                        : m.Groups["fspell"].Success ? m.Groups["fspell"].Value : m.Groups["bspell"].Value,
                Amount = long.Parse(m.Groups["amt"].Value), Mods = m.Groups["mods"].Value, OverTime = true,
            });
        }
        if ((m = Shield.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.DamageShield, Target = Name(m.Groups["tgt"].Value, owner),
                Source = m.Groups["src"].Success ? Name(m.Groups["src"].Value, owner) : owner,
                Ability = m.Groups["ds"].Value, Amount = long.Parse(m.Groups["amt"].Value),
            });
        if ((m = OldShield.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.DamageShield, Target = Name(m.Groups["tgt"].Value, owner), Source = Unknown,
                Ability = "non-melee", Amount = long.Parse(m.Groups["amt"].Value),
            });
        if ((m = Heal.Match(msg)).Success)
        {
            var src = Name(m.Groups["src"].Value, owner);
            var tgtRaw = m.Groups["tgt"].Value;
            var tgt = tgtRaw is "itself" or "himself" or "herself" or "themselves" or "yourself" ? src : Name(tgtRaw, owner);
            return Combat(new CombatEvent
            {
                Kind = EventKind.Heal, Source = src, Target = tgt, Amount = long.Parse(m.Groups["amt"].Value),
                Full = m.Groups["full"].Success ? long.Parse(m.Groups["full"].Value) : 0,
                Ability = m.Groups["spell"].Success ? m.Groups["spell"].Value : "Unknown",
                OverTime = m.Groups["hot"].Success, Mods = m.Groups["mods"].Value,
            });
        }
        if ((m = HealedBy.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.Heal, Source = Unknown, Target = Name(m.Groups["tgt"].Value, owner),
                Amount = long.Parse(m.Groups["amt"].Value), Full = m.Groups["full"].Success ? long.Parse(m.Groups["full"].Value) : 0,
                Ability = m.Groups["spell"].Success ? m.Groups["spell"].Value : Unknown, Mods = m.Groups["mods"].Value,
            });
        if ((m = YouSlew.Match(msg)).Success)
            return Combat(new CombatEvent { Kind = EventKind.Death, Source = owner, Target = Name(m.Groups["tgt"].Value, owner) });
        if ((m = Slain.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.Death, Source = Name(m.Groups["src"].Value, owner), Target = Name(m.Groups["tgt"].Value, owner),
            });
        if ((m = Died.Match(msg)).Success)
            return Combat(new CombatEvent { Kind = EventKind.Death, Source = "", Target = Name(m.Groups["tgt"].Value, owner) });
        if ((m = PetTold.Match(msg)).Success)
            return new ParsedLine { Kind = InfoKind.PetOwner, Name = m.Groups["pet"].Value, Owner = owner };
        if ((m = PetLeader.Match(msg)).Success)
            return new ParsedLine { Kind = InfoKind.PetOwner, Name = m.Groups["pet"].Value, Owner = m.Groups["owner"].Value };
        if ((m = Zone.Match(msg)).Success && IsZoneName(m.Groups["zone"].Value))
            return new ParsedLine { Kind = InfoKind.Zone, Name = m.Groups["zone"].Value };
        return MightBeInfo(msg) ? ParseInfo(owner, msg) : null;
    }

    static ParsedLine? ParseInfo(string owner, string msg)
    {
        Match m;
        if ((m = Cast.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.Cast, Source = Name(m.Groups["src"].Value, owner), Ability = m.Groups["spell"].Value,
                Mods = m.Groups["how"].Value.Contains("sing", StringComparison.Ordinal) ? "song" : "",
            });
        if ((m = Stopped.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = m.Groups["what"].Value[0] == 'f' ? EventKind.Fizzle : EventKind.Interrupt,
                Source = m.Groups["src"].Success ? Name(m.Groups["src"].Value, owner) : owner, Ability = m.Groups["spell"].Value,
            });
        if ((m = Resisted.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.Resist, Source = owner, Target = Name(m.Groups["tgt"].Value, owner), Ability = m.Groups["spell"].Value,
            });
        if ((m = Awakened.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.Awaken, Source = Name(m.Groups["src"].Value, owner), Target = Name(m.Groups["tgt"].Value, owner),
            });
        if ((m = Activate.Match(msg)).Success)
            return Combat(new CombatEvent
            {
                Kind = EventKind.Cast, Source = Name(m.Groups["src"].Value, owner), Ability = m.Groups["spell"].Value, Mods = "disc",
            });
        if ((m = Xp.Match(msg)).Success)
            return new ParsedLine { Kind = InfoKind.Xp, Value = double.Parse(m.Groups["pct"].Value, System.Globalization.CultureInfo.InvariantCulture) };
        if ((m = Level.Match(msg)).Success)
            return new ParsedLine { Kind = InfoKind.Level, Value = int.Parse(m.Groups["lvl"].Value) };
        if ((m = AaPoint.Match(msg)).Success)
            return new ParsedLine { Kind = InfoKind.AaPoint, Value = m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value) : 1 };
        if ((m = Loot.Match(msg)).Success)
        {
            var item = m.Groups["item"].Value;
            long qty = 1;
            int sp = item.IndexOf(' ');
            if (sp > 0 && long.TryParse(item.AsSpan(0, sp), out long n)) { qty = n; item = item[(sp + 1)..]; }
            else if (item.StartsWith("a ", StringComparison.Ordinal)) item = item[2..];
            else if (item.StartsWith("an ", StringComparison.Ordinal)) item = item[3..];
            return Combat(new CombatEvent
            {
                Kind = EventKind.Loot, Source = Name(m.Groups["who"].Value, owner), Target = Name(m.Groups["corpse"].Value, owner),
                Ability = item, Amount = qty,
            });
        }
        if ((m = Coin.Match(msg)).Success)
        {
            long copper = 0;
            foreach (Match c in CoinPart.Matches(m.Groups["coin"].Value))
                copper += long.Parse(c.Groups["n"].Value) * (c.Groups["unit"].Value[0] switch { 'p' => 1000, 'g' => 100, 's' => 10, _ => 1 });
            return new ParsedLine
            {
                Kind = InfoKind.Coin, Value = copper,
                Text = m.Groups["item"].Success ? m.Groups["item"].Value : msg.EndsWith("corpse.", StringComparison.Ordinal) ? "corpse" : "split",
            };
        }
        if ((m = Who.Match(msg)).Success)
            return new ParsedLine
            {
                Kind = InfoKind.Who, Name = m.Groups["name"].Value, Value = int.Parse(m.Groups["lvl"].Value),
                Text = m.Groups["class"].Success ? m.Groups["class"].Value : m.Groups["title"].Value,
            };
        return null;
    }

    static ParsedLine Combat(CombatEvent e) => new() { Kind = InfoKind.Combat, Event = e };

    static MissKind MissReason(string rest)
    {
        if (rest.EndsWith("misses") || rest.EndsWith("miss")) return MissKind.Miss;
        if (rest.Contains("dodge")) return MissKind.Dodge;
        if (rest.Contains("parr")) return MissKind.Parry;
        if (rest.Contains("ripost")) return MissKind.Riposte;
        if (rest.Contains("block")) return MissKind.Block;
        if (rest.Contains("INVULNERABLE", StringComparison.OrdinalIgnoreCase)) return MissKind.Invulnerable;
        if (rest.Contains("absorb") || rest.Contains("skin")) return MissKind.Rune;
        return MissKind.Other;
    }

    /// <summary>Replaces first/second person with the log owner and gives every name one canonical spelling.</summary>
    public static string Name(string raw, string owner)
    {
        switch (raw)
        {
            case "You": case "YOU": case "you": case "Your": case "YOUR": case "your": case "yourself": return owner;
        }
        if (raw.StartsWith("Your pet", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("your pet", StringComparison.Ordinal))
            return owner + "`s pet";
        // "Name's pet" / "Name`s warder": one spelling for the possessive.
        int i = raw.IndexOf("'s ", StringComparison.Ordinal);
        if (i > 0 && raw.IndexOf(' ') == i + 2) raw = raw[..i] + "`s " + raw[(i + 3)..];
        if (raw.Length > 0 && char.IsLower(raw[0])) raw = char.ToUpperInvariant(raw[0]) + raw[1..];
        return raw;
    }
}
