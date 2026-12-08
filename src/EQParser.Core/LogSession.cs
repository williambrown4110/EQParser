using System.Text;

namespace EQParser.Core;

/// <summary>Reads one log file: seeks by time, then returns new complete lines as the game writes them.</summary>
public sealed class LogTailer
{
    public string Path { get; }
    public string Owner { get; }
    public string Server { get; }
    long _offset;
    string _partial = "";

    public LogTailer(string path)
    {
        Path = path;
        var parts = System.IO.Path.GetFileNameWithoutExtension(path).Split('_');
        Owner = parts.Length > 1 ? parts[1] : "Unknown";
        Server = parts.Length > 2 ? parts[2] : "";
    }

    static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);

    public static bool IsLogFile(string path)
    {
        var n = System.IO.Path.GetFileName(path);
        return n.StartsWith("eqlog_", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
               && n.Count(c => c == '_') >= 2;
    }

    /// <summary>Positions the reader at the first line at or after <paramref name="since"/> (binary search).</summary>
    public void SeekTo(DateTime? since)
    {
        _partial = "";
        using var fs = Open(Path);
        if (since == null) { _offset = 0; return; }
        long lo = 0, hi = fs.Length;
        while (hi - lo > 8192)
        {
            long mid = lo + (hi - lo) / 2;
            var t = TimeAfter(fs, mid);
            if (t == null || t >= since) hi = mid; else lo = mid;
        }
        _offset = lo;
        if (lo > 0) _offset = NextLineStart(fs, lo);
        // Step forward to the exact first line.
        while (true)
        {
            fs.Position = _offset;
            var line = ReadLine(fs, out long next);
            if (line == null) break;
            if (LineParser.TryParseTimestamp(line, out var t) && t >= since) break;
            _offset = next;
        }
    }

    /// <summary>Jumps to the end of the file: only lines written from now on will be read.</summary>
    public void SeekToEnd() { using var fs = Open(Path); _offset = fs.Length; _partial = ""; }

    static long NextLineStart(FileStream fs, long pos)
    {
        fs.Position = pos;
        int b;
        while ((b = fs.ReadByte()) != -1) if (b == '\n') return fs.Position;
        return fs.Length;
    }

    static DateTime? TimeAfter(FileStream fs, long pos)
    {
        for (int i = 0; i < 50; i++)
        {
            pos = NextLineStart(fs, pos);
            fs.Position = pos;
            var line = ReadLine(fs, out long next);
            if (line == null) return null;
            if (LineParser.TryParseTimestamp(line, out var t)) return t;
            pos = next;
        }
        return null;
    }

    static string? ReadLine(FileStream fs, out long next)
    {
        var sb = new StringBuilder();
        int b;
        while ((b = fs.ReadByte()) != -1 && b != '\n') sb.Append((char)b);
        next = fs.Position;
        return b == -1 && sb.Length == 0 ? null : sb.ToString().TrimEnd('\r');
    }

    /// <summary>Reads everything new since the last call. A line still being written is kept for next time.</summary>
    public void ReadNew(Action<string> onLine)
    {
        using var fs = Open(Path);
        if (fs.Length < _offset) { _offset = 0; _partial = ""; }   // file was truncated or replaced
        if (fs.Length == _offset) return;
        fs.Position = _offset;
        var buf = new byte[1 << 20];
        int n;
        while ((n = fs.Read(buf, 0, buf.Length)) > 0)
        {
            _offset += n;
            var text = _partial + Encoding.Latin1.GetString(buf, 0, n);
            int start = 0, nl;
            while ((nl = text.IndexOf('\n', start)) >= 0)
            {
                int end = nl > start && text[nl - 1] == '\r' ? nl - 1 : nl;
                if (end > start) onLine(text.Substring(start, end - start));
                start = nl + 1;
            }
            _partial = text[start..];
        }
    }
}

/// <summary>
/// Watches every log in a folder: loads history from a start time, then follows the files live.
/// All results go into <see cref="Tracker"/>; lock its SyncRoot to read them.
/// </summary>
public sealed class LogSession : IDisposable
{
    public string Folder { get; }
    public DateTime? Since { get; }
    public FightTracker Tracker { get; } = new();
    public LogMerger Merger { get; } = new();
    /// <summary>Number of logs being followed. Safe to read from any thread.</summary>
    public int LogCount => Volatile.Read(ref _logCount);
    int _logCount;
    public string Status { get; private set; } = "";
    public long LinesParsed => Interlocked.Read(ref _parsed);
    public bool Live { get; private set; }
    /// <summary>Ignore log files not written to within this time.</summary>
    public TimeSpan MaxFileAge { get; init; } = TimeSpan.FromDays(7);

    readonly List<LogTailer> _tailers = new();
    readonly CancellationTokenSource _cts = new();
    long _parsed;
    Task? _task;

    public LogSession(string folder, DateTime? since) { Folder = folder; Since = since; }

    public event Action? Changed;

    public void Start() => _task = Task.Run(() => Run(_cts.Token));

    void Run(CancellationToken ct)
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(Folder, "eqlog_*.txt").Where(LogTailer.IsLogFile).Order())
                if (DateTime.Now - File.GetLastWriteTime(path) <= MaxFileAge)
                    _tailers.Add(new LogTailer(path));
            lock (Tracker.SyncRoot) foreach (var t in _tailers) t.Players(Tracker);
            Volatile.Write(ref _logCount, _tailers.Count);

            LoadHistory(ct);
            Live = true;
            Status = $"Live: following {_tailers.Count} logs";
            Changed?.Invoke();

            var lastScan = DateTime.Now;
            var buffer = new List<ParsedLine>();
            while (!ct.IsCancellationRequested)
            {
                buffer.Clear();
                foreach (var t in _tailers)
                {
                    try { t.ReadNew(line => Collect(t.Owner, line, buffer)); }
                    catch (IOException) { /* file busy or gone; try again next tick */ }
                }
                if (buffer.Count > 0)
                {
                    // OrderBy is stable: each log's own line order inside a second is kept.
                    var ordered = buffer.OrderBy(p => p.Time).ToList();
                    lock (Tracker.SyncRoot) foreach (var p in ordered) Feed(p);
                    Changed?.Invoke();
                }
                if ((DateTime.Now - lastScan).TotalSeconds > 5) { lastScan = DateTime.Now; ScanForNewLogs(); }
                ct.WaitHandle.WaitOne(250);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Status = "Error: " + ex.Message;
            Changed?.Invoke();
        }
    }

    void LoadHistory(CancellationToken ct)
    {
        var all = new List<ParsedLine>();
        int i = 0;
        foreach (var t in _tailers)
        {
            ct.ThrowIfCancellationRequested();
            Status = $"Loading {t.Owner} ({++i}/{_tailers.Count})...";
            Changed?.Invoke();
            t.SeekTo(Since);
            t.ReadNew(line => Collect(t.Owner, line, all));
        }
        Status = $"Merging {all.Count:N0} events...";
        Changed?.Invoke();
        // Stable sort by time keeps each log's own order inside a second.
        var sorted = all.Select((p, idx) => (p, idx)).OrderBy(x => x.p.Time).ThenBy(x => x.idx).Select(x => x.p);
        lock (Tracker.SyncRoot) foreach (var p in sorted) Feed(p);
    }

    void ScanForNewLogs()
    {
        var known = _tailers.Select(t => t.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(Folder, "eqlog_*.txt").Where(LogTailer.IsLogFile))
        {
            if (known.Contains(path) || DateTime.Now - File.GetLastWriteTime(path) > TimeSpan.FromMinutes(1)) continue;
            var t = new LogTailer(path);
            t.SeekToEnd();
            lock (Tracker.SyncRoot) t.Players(Tracker);
            _tailers.Add(t);
            Volatile.Write(ref _logCount, _tailers.Count);
        }
    }

    void Collect(string owner, string line, List<ParsedLine> into)
    {
        Interlocked.Increment(ref _parsed);
        var p = LineParser.Parse(owner, line);
        if (p != null) into.Add(p);
    }

    void Feed(ParsedLine p)
    {
        if (p.Kind == InfoKind.Combat && p.Event != null)
        {
            var e = Merger.Add(p.Event);
            if (e != null) Tracker.Add(e);
        }
        else Tracker.Add(p);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _task?.Wait(2000); } catch (AggregateException) { }
        _cts.Dispose();
    }
}

static class TailerExt
{
    public static void Players(this LogTailer t, FightTracker tracker) => tracker.Registry.AddPlayer(t.Owner);
}
