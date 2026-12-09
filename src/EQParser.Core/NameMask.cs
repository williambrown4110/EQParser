namespace EQParser.Core;

/// <summary>
/// Replaces character names with their class ("Ranger", or "Ranger 1" and "Ranger 2" when there are two), or
/// "Player 1" when the class is not known, so a parse can be shown without giving the names away. Pets become
/// "Ranger's pet". Mob names are left alone.
/// </summary>
public sealed class NameMask
{
    readonly EntityRegistry _reg;
    readonly Dictionary<string, string> _alias = new(StringComparer.Ordinal);

    public NameMask(EntityRegistry reg)
    {
        _reg = reg;
        var names = reg.Players.Concat(reg.Allies).Concat(reg.Classes.Keys)
            .Concat(reg.Identities.Where(kv => kv.Value.Type == IdentityType.Player).Select(kv => kv.Key))
            .Where(n => reg.OwnerOf(n) == null).Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal);
        foreach (var g in names.GroupBy(n => reg.ClassNameOf(n) is { Length: > 0 } c ? c : "Player"))
        {
            var list = g.ToList();
            for (int i = 0; i < list.Count; i++)
                _alias[list[i]] = list.Count == 1 && g.Key != "Player" ? g.Key : $"{g.Key} {i + 1}";
        }
    }

    public string Of(string name)
    {
        if (_alias.TryGetValue(name, out var a)) return a;
        return _reg.OwnerOf(name) is { } owner && _alias.TryGetValue(owner, out var o) ? o + "'s pet" : name;
    }
}
