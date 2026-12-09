namespace EQParser.Core;

public enum IdentityType { Auto, Player, Pet, Mob }

/// <summary>What the user says a name is, overriding what the parser worked out. Empty fields leave that part alone.</summary>
public sealed class Identity
{
    public IdentityType Type { get; set; }
    public string Class { get; set; } = "";
    /// <summary>For a pet: whose it is.</summary>
    public string Owner { get; set; } = "";
    /// <summary>A group name of the user's choosing, for the "By group" totals.</summary>
    public string Group { get; set; } = "";
    public bool IsEmpty => Type == IdentityType.Auto && Class.Length == 0 && Owner.Length == 0 && Group.Length == 0;
}

/// <summary>Knows who is on our side: log owners, their pets, and anyone they heal.</summary>
public sealed class EntityRegistry
{
    readonly HashSet<string> _players = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _petOwner = new(StringComparer.Ordinal);
    readonly HashSet<string> _allies = new(StringComparer.Ordinal);

    readonly Dictionary<string, (string Class, int Level, bool Sure)> _classes = new(StringComparer.Ordinal);

    readonly Dictionary<string, Identity> _fixed = new(StringComparer.Ordinal);

    /// <summary>The user's corrections, by name.</summary>
    public IReadOnlyDictionary<string, Identity> Identities => _fixed;

    public void SetIdentity(string name, Identity? id)
    {
        if (id == null || id.IsEmpty) _fixed.Remove(name);
        else _fixed[name] = id;
    }

    public string GroupOf(string name) => _fixed.TryGetValue(name, out var f) ? f.Group : "";

    /// <summary>The class without the level; empty when not known.</summary>
    public string ClassNameOf(string name) =>
        _fixed.TryGetValue(name, out var f) && f.Class.Length > 0 ? f.Class : _classes.TryGetValue(name, out var c) ? c.Class : "";

    public IReadOnlyCollection<string> Players => _players;
    public IReadOnlyCollection<string> Allies => _allies;
    public IReadOnlyDictionary<string, (string Class, int Level, bool Sure)> Classes => _classes;

    /// <summary>Class from /who (sure) or guessed from what the character does (not sure; never replaces a sure one).</summary>
    public void SetClass(string name, string cls, int level, bool sure)
    {
        if (!sure && _classes.ContainsKey(name)) return;
        if (sure && level == 0 && _classes.TryGetValue(name, out var old)) level = old.Level;
        _classes[name] = (cls, level, sure);
    }

    /// <summary>The game's spell list; without it the class is only known from /who and a few telltale attacks.</summary>
    public SpellClasses? Spells { get; set; }

    readonly Dictionary<string, (HashSet<string> Seen, int[] Votes)> _casts = new(StringComparer.Ordinal);

    /// <summary>
    /// Guesses the class from the spells and disciplines a character uses: each different one is a vote for every class
    /// that has it. A class is named once it has 3 votes and leads; a clicked item's spell is outvoted by the rest.
    /// </summary>
    public void NoteCast(string name, string spell)
    {
        if (Spells == null || (_classes.TryGetValue(name, out var known) && known.Sure)) return;
        if (_fixed.TryGetValue(name, out var f) && f.Class.Length > 0) return;
        ushort mask = Spells.MaskOf(spell);
        if (mask == 0) return;
        if (!_casts.TryGetValue(name, out var c)) _casts[name] = c = (new HashSet<string>(StringComparer.Ordinal), new int[SpellClasses.Names.Length]);
        if (!c.Seen.Add(spell)) return;
        int best = -1, second = 0;
        for (int i = 0; i < c.Votes.Length; i++)
        {
            if ((mask & (1 << i)) != 0) c.Votes[i]++;
            if (best < 0 || c.Votes[i] > c.Votes[best]) { if (best >= 0) second = Math.Max(second, c.Votes[best]); best = i; }
            else second = Math.Max(second, c.Votes[i]);
        }
        if (c.Votes[best] >= 3 && c.Votes[best] > second)
            _classes[name] = (SpellClasses.Names[best], _classes.TryGetValue(name, out var old) ? old.Level : 0, false);
    }

    /// <summary>"Rogue" or "46 Rogue" when the level is known; empty when the class is not known.</summary>
    public string ClassOf(string name)
    {
        string cls = ClassNameOf(name);
        return cls.Length > 0 && _classes.TryGetValue(name, out var c) && c.Level > 0 && c.Class == cls ? $"{c.Level} {cls}" : cls;
    }
    public IReadOnlyDictionary<string, string> Pets => _petOwner;

    public void AddPlayer(string name) => _players.Add(name);
    public void AddPet(string pet, string owner) { if (pet != owner) _petOwner[pet] = owner; }
    public void AddAlly(string name) { if (!_players.Contains(name)) _allies.Add(name); }

    internal void CopyFrom(EntityRegistry o)
    {
        _players.UnionWith(o._players);
        _allies.UnionWith(o._allies);
        foreach (var (pet, owner) in o._petOwner) _petOwner[pet] = owner;
        foreach (var (name, c) in o._classes) _classes[name] = c;
    }

    /// <summary>The owner of a pet, ward or warder, or null.</summary>
    public string? OwnerOf(string name)
    {
        if (_fixed.TryGetValue(name, out var f))
        {
            if (f.Type == IdentityType.Pet && f.Owner.Length > 0 && f.Owner != name) return f.Owner;
            if (f.Type is IdentityType.Player or IdentityType.Mob) return null;
        }
        if (_petOwner.TryGetValue(name, out var o)) return o;
        int i = name.IndexOf("`s ", StringComparison.Ordinal);
        return i > 0 ? name[..i] : null;
    }

    public bool IsFriendly(string name) => IsFriendly(name, 0);

    bool IsFriendly(string name, int depth)
    {
        if (_fixed.TryGetValue(name, out var f))
        {
            if (f.Type == IdentityType.Mob) return false;
            if (f.Type == IdentityType.Player) return true;
        }
        return _players.Contains(name) || _allies.Contains(name)
            || (depth < 3 && OwnerOf(name) is { } o && IsFriendly(o, depth + 1));
    }

    /// <summary>A single capitalised word with no article is what player and pet names look like.</summary>
    public static bool LooksLikePlayer(string name) =>
        name.Length > 2 && char.IsUpper(name[0]) && !name.Contains(' ') && !name.Contains('`');

    /// <summary>Who gets credit: the pet's owner when pets are combined.</summary>
    public string CreditTo(string name, bool combinePets) =>
        combinePets && OwnerOf(name) is { } o ? o : name;
}
