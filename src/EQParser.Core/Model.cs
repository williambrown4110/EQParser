namespace EQParser.Core;

public enum EventKind
{
    Melee, Spell, Dot, DamageShield, Miss, Heal, Death,
    /// <summary>Source started casting, singing or activating Ability. Mods is "song" or "disc" for those.</summary>
    Cast,
    Interrupt, Fizzle,
    /// <summary>Target resisted Source's Ability.</summary>
    Resist,
    /// <summary>Source woke Target (broke a mez).</summary>
    Awaken,
    /// <summary>Source looted Amount of Ability from Target's corpse.</summary>
    Loot,
}

/// <summary>Why an attack did no damage.</summary>
public enum MissKind { None, Miss, Dodge, Parry, Riposte, Block, Invulnerable, Rune, Other }

/// <summary>
/// One combat line, with "You"/"YOUR"/"itself" already replaced by real names,
/// so the same action seen from several logs produces identical events.
/// </summary>
public sealed class CombatEvent
{
    public DateTime Time;
    public EventKind Kind;
    public string Source = "";
    public string Target = "";
    /// <summary>Damage or actual healing done.</summary>
    public long Amount;
    /// <summary>Heals only: full heal value including overheal (0 = not shown).</summary>
    public long Full;
    /// <summary>Melee skill ("slash"), spell name, or damage-shield type ("frost").</summary>
    public string Ability = "";
    /// <summary>Spell damage type: magic, fire, cold, chromatic...</summary>
    public string DamageType = "";
    /// <summary>The trailing "(Critical Double Bow Shot)" text, without the brackets.</summary>
    public string Mods = "";
    public MissKind Miss;
    public bool OverTime;
    /// <summary>The first log this event was read from.</summary>
    public string LogOwner = "";

    public bool IsDamage => Kind is EventKind.Melee or EventKind.Spell or EventKind.Dot or EventKind.DamageShield;
    public bool IsCrit => Mods.Contains("Critical", StringComparison.Ordinal)
                       || Mods.Contains("Crippling", StringComparison.Ordinal);

    public override string ToString() =>
        $"{Time:HH:mm:ss} {Kind} {Source} -> {Target} {Amount}{(Full > 0 ? $" ({Full})" : "")} [{Ability}]"
        + (Miss != MissKind.None ? $" {Miss}" : "") + (Mods.Length > 0 ? $" ({Mods})" : "");
}

public enum InfoKind { Combat, PetOwner, Zone, Xp, Level, AaPoint, Coin, Who }

/// <summary>What one log line turned out to be.</summary>
public sealed class ParsedLine
{
    public InfoKind Kind;
    public DateTime Time;
    public string LogOwner = "";
    public CombatEvent? Event;
    /// <summary>PetOwner: the pet's name. Zone: the zone name.</summary>
    public string Name = "";
    /// <summary>PetOwner: the owner's name.</summary>
    public string Owner = "";
    /// <summary>Coin: "split", "corpse" or the item sold. Who: the class.</summary>
    public string Text = "";
    /// <summary>Xp: percent of a level. Level and Who: the level. AaPoint: points. Coin: copper.</summary>
    public double Value;
}
