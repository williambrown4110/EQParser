namespace EQParser.Core;

/// <summary>Knows who is on our side: log owners, their pets, and anyone they heal.</summary>
public sealed class EntityRegistry
{
    readonly HashSet<string> _players = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _petOwner = new(StringComparer.Ordinal);
    readonly HashSet<string> _allies = new(StringComparer.Ordinal);

    readonly Dictionary<string, (string Class, int Level, bool Sure)> _classes = new(StringComparer.Ordinal);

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

    /// <summary>"Rogue" or "46 Rogue" when the level is known; empty when the class is not known.</summary>
    public string ClassOf(string name) =>
        _classes.TryGetValue(name, out var c) ? c.Level > 0 ? $"{c.Level} {c.Class}" : c.Class : "";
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
        if (_petOwner.TryGetValue(name, out var o)) return o;
        int i = name.IndexOf("`s ", StringComparison.Ordinal);
        return i > 0 ? name[..i] : null;
    }

    public bool IsFriendly(string name) =>
        _players.Contains(name) || _allies.Contains(name) || (OwnerOf(name) is { } o && IsFriendly(o));

    /// <summary>A single capitalised word with no article is what player and pet names look like.</summary>
    public static bool LooksLikePlayer(string name) =>
        name.Length > 2 && char.IsUpper(name[0]) && !name.Contains(' ') && !name.Contains('`');

    /// <summary>Who gets credit: the pet's owner when pets are combined.</summary>
    public string CreditTo(string name, bool combinePets) =>
        combinePets && OwnerOf(name) is { } o ? o : name;
}
