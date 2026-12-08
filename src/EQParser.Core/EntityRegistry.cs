namespace EQParser.Core;

/// <summary>Knows who is on our side: log owners, their pets, and anyone they heal.</summary>
public sealed class EntityRegistry
{
    readonly HashSet<string> _players = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _petOwner = new(StringComparer.Ordinal);
    readonly HashSet<string> _allies = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Players => _players;
    public IReadOnlyDictionary<string, string> Pets => _petOwner;

    public void AddPlayer(string name) => _players.Add(name);
    public void AddPet(string pet, string owner) { if (pet != owner) _petOwner[pet] = owner; }
    public void AddAlly(string name) { if (!_players.Contains(name)) _allies.Add(name); }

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
