using System.Text;

namespace EQParser.Core;

/// <summary>
/// Keeps every fight already read in one file, with how far each log was read, so the next start
/// only reads what the game has written since. Strings are written once and referred to by number.
/// </summary>
public sealed class FightStore
{
    const int Version = 1;
    const uint Magic = 0x53515145;   // "EQQS"
    /// <summary>Fights older than this are dropped when saving.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(60);

    public sealed class LogMark
    {
        public string Path = "";
        public long Offset;
        /// <summary>The bytes just before <see cref="Offset"/>: proof the file is still the one that was read.</summary>
        public byte[] Tail = [];
    }

    /// <summary>The stored fights start here; MinValue = from the start of the logs.</summary>
    public DateTime CoveredFrom;
    public DateTime SavedAt;
    public List<LogMark> Logs { get; } = new();

    public static string PathFor(string appFolder, string logFolder)
    {
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(logFolder).ToLowerInvariant())))[..12];
        return System.IO.Path.Combine(appFolder, $"fights-{id}.bin");
    }

    sealed class Writer(Stream s) : BinaryWriter(s, Encoding.UTF8)
    {
        readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
        public void Str(string v)
        {
            if (_ids.TryGetValue(v, out int id)) { Write7BitEncodedInt(id); return; }
            Write7BitEncodedInt(_ids.Count);
            _ids[v] = _ids.Count;
            Write(v);
        }
        public void Time(DateTime t) => Write(t.Ticks);
    }

    sealed class Reader(Stream s) : BinaryReader(s, Encoding.UTF8)
    {
        readonly List<string> _strings = new();
        public string Str()
        {
            int id = Read7BitEncodedInt();
            if (id < _strings.Count) return _strings[id];
            if (id != _strings.Count) throw new InvalidDataException("bad string id");
            var v = ReadString();
            _strings.Add(v);
            return v;
        }
        public DateTime Time() => new(ReadInt64());
    }

    /// <summary>Writes everything to <paramref name="path"/> (through a temporary file). Call with the tracker locked.</summary>
    public void Save(string path, FightTracker t)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        SavedAt = DateTime.Now;
        var cutoff = SavedAt - Keep;
        if (CoveredFrom < cutoff && t.Encounters.Count > 0 && t.Encounters[0].End < cutoff) CoveredFrom = cutoff;
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var w = new Writer(fs))
        {
            w.Write(Magic); w.Write(Version);
            w.Time(CoveredFrom); w.Time(SavedAt);
            w.Write(Logs.Count);
            foreach (var l in Logs) { w.Write(l.Path); w.Write(l.Offset); w.Write(l.Tail.Length); w.Write(l.Tail); }

            var reg = t.Registry;
            w.Write(reg.Players.Count); foreach (var p in reg.Players) w.Str(p);
            w.Write(reg.Allies.Count); foreach (var p in reg.Allies) w.Str(p);
            w.Write(reg.Pets.Count); foreach (var (pet, owner) in reg.Pets) { w.Str(pet); w.Str(owner); }
            w.Write(reg.Classes.Count);
            foreach (var (name, c) in reg.Classes) { w.Str(name); w.Str(c.Class); w.Write(c.Level); w.Write(c.Sure); }

            t.WriteState(w.Str);
            var encs = t.Encounters.Where(e => e.End >= cutoff).ToList();
            w.Write(encs.Count);
            foreach (var enc in encs)
            {
                w.Write(enc.Id); w.Time(enc.Start); w.Time(enc.End); w.Str(enc.Zone); w.Write(enc.DamageDealt);
                w.Write(enc.Fights.Count);
                foreach (var f in enc.Fights)
                {
                    w.Str(f.Npc); w.Time(f.Start); w.Time(f.End); w.Write(f.Dead); w.Str(f.KilledBy);
                    w.Write(f.Damage); w.Write(f.XpSum); w.Write(f.XpCount);
                }
                w.Write(enc.Events.Count);
                foreach (var e in enc.Events)
                {
                    w.Write((int)(e.Time - enc.Start).TotalSeconds);
                    w.Write((byte)e.Kind); w.Str(e.Source); w.Str(e.Target); w.Write7BitEncodedInt64(e.Amount);
                    w.Write7BitEncodedInt64(e.Full); w.Str(e.Ability); w.Str(e.DamageType); w.Str(e.Mods);
                    w.Write((byte)e.Miss); w.Write(e.OverTime); w.Str(e.LogOwner);
                }
            }
            var gains = t.Gains.Where(g => g.Time >= cutoff).ToList();
            w.Write(gains.Count);
            foreach (var g in gains) { w.Time(g.Time); w.Str(g.Owner); w.Str(g.Zone); w.Write((byte)g.Kind); w.Write(g.Value); w.Str(g.Text); }
        }
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Reads a store into an empty tracker. Returns null (and leaves the tracker alone) if there is none or it cannot be used.</summary>
    public static FightStore? Load(string path, FightTracker into)
    {
        if (!File.Exists(path)) return null;
        var t = new FightTracker();   // read into a scratch tracker first: a damaged file must not leave half a state
        var store = new FightStore();
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            using var r = new Reader(fs);
            if (r.ReadUInt32() != Magic || r.ReadInt32() != Version) return null;
            store.CoveredFrom = r.Time(); store.SavedAt = r.Time();
            for (int n = r.ReadInt32(); n > 0; n--)
                store.Logs.Add(new LogMark { Path = r.ReadString(), Offset = r.ReadInt64(), Tail = r.ReadBytes(r.ReadInt32()) });

            var reg = t.Registry;
            for (int n = r.ReadInt32(); n > 0; n--) reg.AddPlayer(r.Str());
            for (int n = r.ReadInt32(); n > 0; n--) reg.AddAlly(r.Str());
            for (int n = r.ReadInt32(); n > 0; n--) { var pet = r.Str(); reg.AddPet(pet, r.Str()); }
            for (int n = r.ReadInt32(); n > 0; n--) { var name = r.Str(); var cls = r.Str(); int lvl = r.ReadInt32(); reg.SetClass(name, cls, lvl, r.ReadBoolean()); }

            t.ReadState(r.Str);
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                var enc = new Encounter { Id = r.ReadInt32(), Start = r.Time(), End = r.Time(), Zone = r.Str(), DamageDealt = r.ReadInt64() };
                for (int k = r.ReadInt32(); k > 0; k--)
                    enc.Fights.Add(new Fight
                    {
                        Npc = r.Str(), Start = r.Time(), End = r.Time(), Dead = r.ReadBoolean(), KilledBy = r.Str(),
                        Damage = r.ReadInt64(), XpSum = r.ReadDouble(), XpCount = r.ReadInt32(),
                    });
                int events = r.ReadInt32();
                enc.Events.Capacity = events;
                for (int k = 0; k < events; k++)
                    enc.Events.Add(new CombatEvent
                    {
                        Time = enc.Start.AddSeconds(r.ReadInt32()), Kind = (EventKind)r.ReadByte(), Source = r.Str(), Target = r.Str(),
                        Amount = r.Read7BitEncodedInt64(), Full = r.Read7BitEncodedInt64(), Ability = r.Str(), DamageType = r.Str(),
                        Mods = r.Str(), Miss = (MissKind)r.ReadByte(), OverTime = r.ReadBoolean(), LogOwner = r.Str(),
                    });
                t.Encounters.Add(enc);
            }
            for (int n = r.ReadInt32(); n > 0; n--)
                t.Gains.Add(new Gain { Time = r.Time(), Owner = r.Str(), Zone = r.Str(), Kind = (GainKind)r.ReadByte(), Value = r.ReadDouble(), Text = r.Str() });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            return null;
        }
        into.TakeFrom(t);
        return store;
    }
}
