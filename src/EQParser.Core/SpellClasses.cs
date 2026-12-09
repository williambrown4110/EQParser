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
    const int FirstClassField = 36;   // 16 fields, one level per class; 255 = the class cannot cast it

    readonly Dictionary<string, ushort> _mask = new(StringComparer.Ordinal);

    public int Count => _mask.Count;

    /// <summary>One bit per class in <see cref="Names"/>; 0 when the spell is unknown or no class has it.</summary>
    public ushort MaskOf(string spell) => _mask.TryGetValue(spell, out var m) ? m : (ushort)0;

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
        for (int field = 0; field < FirstClassField + Names.Length; field++)
        {
            int end = span.IndexOf('^');
            if (end < 0) return;
            var value = span[..end];
            span = span[(end + 1)..];
            if (field == 1) name = value.ToString();
            else if (field >= FirstClassField && int.TryParse(value, out int level) && level is >= 1 and <= 254)
                mask |= (ushort)(1 << (field - FirstClassField));
        }
        if (name is { Length: > 0 }) Add(name, mask);
    }
}
