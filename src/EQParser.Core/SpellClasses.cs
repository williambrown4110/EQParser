using System.Text;

namespace EQParser.Core;

/// <summary>Which classes can cast each spell, read from the game's own spells_us.txt (it sits beside the Logs folder).</summary>
public sealed class SpellClasses
{
    public static readonly string[] Names =
    {
        "Warrior", "Cleric", "Paladin", "Ranger", "Shadow Knight", "Druid", "Monk", "Bard",
        "Rogue", "Shaman", "Necromancer", "Wizard", "Magician", "Enchanter", "Beastlord", "Berserker",
    };
    const int FormulaField = 11, TicksField = 12;   // how long the effect lasts: a formula number and 6-second ticks
    const int FirstClassField = 36;   // 16 fields, one level per class; 255 = the class cannot cast it

    readonly Dictionary<string, ushort> _mask = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> _seconds = new(StringComparer.Ordinal);

    public int Count => _mask.Count;

    /// <summary>One bit per class in <see cref="Names"/>; 0 when the spell is unknown or no class has it.</summary>
    public ushort MaskOf(string spell) => _mask.TryGetValue(spell, out var m) ? m : (ushort)0;

    /// <summary>
    /// About how long the spell's effect lasts, in seconds; 0 when it has no duration or is permanent. This is the
    /// file's own figure: focus items and abilities that extend it are not known.
    /// </summary>
    public int DurationOf(string spell) => _seconds.GetValueOrDefault(spell);

    public void AddDuration(string spell, int seconds)
    {
        if (seconds > _seconds.GetValueOrDefault(spell)) _seconds[spell] = seconds;
    }

    public void Add(string spell, ushort mask)
    {
        if (mask != 0) _mask[spell] = (ushort)(MaskOf(spell) | mask);
    }

    /// <summary>The spell file of the game the logs belong to, or null when it is not there or not readable.</summary>
    public static SpellClasses? ForLogFolder(string logFolder)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(logFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var file = dir == null ? null : Path.Combine(dir, "spells_us.txt");
            return file != null && File.Exists(file) ? Load(file) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    public static SpellClasses Load(string file)
    {
        var s = new SpellClasses();
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        using var r = new StreamReader(fs, Encoding.Latin1);
        while (r.ReadLine() is { } line) s.AddLine(line);
        return s;
    }

    /// <summary>One line of spells_us.txt: fields separated by '^', the name second.</summary>
    public void AddLine(string line)
    {
        var span = line.AsSpan();
        string? name = null;
        ushort mask = 0;
        int formula = 0, ticks = 0;
        for (int field = 0; field < FirstClassField + Names.Length; field++)
        {
            int end = span.IndexOf('^');
            if (end < 0) return;
            var value = span[..end];
            span = span[(end + 1)..];
            if (field == 1) name = value.ToString();
            else if (field == FormulaField) int.TryParse(value, out formula);
            else if (field == TicksField) int.TryParse(value, out ticks);
            else if (field >= FirstClassField && int.TryParse(value, out int level) && level is >= 1 and <= 254)
                mask |= (ushort)(1 << (field - FirstClassField));
        }
        if (name is not { Length: > 0 }) return;
        Add(name, mask);
        if (formula is not (0 or 50 or 51) && ticks > 0) AddDuration(name, ticks * 6);   // 50 and 51 = permanent
    }
}
