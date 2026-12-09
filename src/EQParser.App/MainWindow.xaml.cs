using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using EQParser.Core;
using Microsoft.Win32;

namespace EQParser.App;

public sealed class EncounterRow : INotifyPropertyChanged
{
    public required Encounter Encounter { get; init; }
    public DateTime Start => Encounter.Start;
    public string Title { get; private set; } = "";
    public int Seconds { get; private set; }
    public double Dps { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Call with the tracker locked.</summary>
    public void Update()
    {
        Title = Encounter.Title;
        Seconds = (int)Encounter.Duration.TotalSeconds;
        Dps = Encounter.DamageDealt / Math.Max(1.0, Seconds);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

public sealed class ActorRow
{
    public required ActorStat Stat { get; init; }
    public string Name => Stat.Name;
    public string Class => Stat.Class;
    public long Total => Stat.Total;
    public double PerSecond => Stat.PerSecond;
    public double Pct => Stat.Pct;
    public int Hits => Stat.Hits;
    public double HitPct => Stat.HitPct;
    public double CritPct => Stat.CritPct;
    public long Max => Stat.Max;
    public long Overheal => Stat.Overheal;
    public int ActiveSeconds => Stat.ActiveSeconds;
    public string AvoidedText => string.Join("  ", Stat.Avoided.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}"));
    public required Brush Bar { get; init; }
    public double BarWidth { get; init; }
}

/// <summary>One row of the Names tab: what the parser made of a name, and the user's corrections.</summary>
public sealed class IdentityRow
{
    public required string Name { get; init; }
    public string Seen { get; init; } = "";
    public string ClassSeen { get; init; } = "";
    public string Type { get; set; } = "Auto";
    public string Class { get; set; } = "";
    public string Owner { get; set; } = "";
    public string Group { get; set; } = "";
}

sealed class Settings
{
    public string Folder { get; set; } = "";
    public int Since { get; set; } = 1;
    public bool CombinePets { get; set; } = true;
    public bool HideNames { get; set; }
    public bool ByGroup { get; set; }
    /// <summary>The user's corrections from the Names tab, by character or mob name.</summary>
    public Dictionary<string, Identity> Identities { get; set; } = new();

    static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EQParser", "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathName)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            File.WriteAllText(PathName, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

public partial class MainWindow : Window
{
    static readonly string[] DefaultFolders =
    [
        @"C:\Users\Public\Daybreak Game Company\Installed Games\EverQuest\Logs",
        @"C:\Program Files (x86)\Steam\steamapps\common\Everquest F2P\Logs",
        @"C:\EverQuest\Logs",
    ];

    static readonly Color[] Palette =
    [
        Color.FromRgb(0x5B, 0x8D, 0xEF), Color.FromRgb(0xF2, 0x8E, 0x2B), Color.FromRgb(0x4C, 0xC9, 0x7A),
        Color.FromRgb(0xE1, 0x57, 0x59), Color.FromRgb(0xB0, 0x7A, 0xE8), Color.FromRgb(0xED, 0xC9, 0x48),
        Color.FromRgb(0x4E, 0xC5, 0xD6), Color.FromRgb(0xFF, 0x9D, 0xA7), Color.FromRgb(0x9C, 0xA3, 0xAF),
        Color.FromRgb(0x8C, 0xD1, 0x3E),
    ];

    readonly Settings _settings = Settings.Load();
    readonly ObservableCollection<EncounterRow> _encounters = new();
    readonly Dictionary<string, Color> _colors = new(StringComparer.Ordinal);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    LogSession? _session;
    volatile bool _dirty;
    bool _selectingProgrammatically;
    EncounterReport? _report;
    MeterWindow? _meter;
    /// <summary>How many of the tracker's encounters have been looked at so far.</summary>
    int _seen;
    /// <summary>Encounters not listed yet because the group has done no damage in them.</summary>
    readonly List<Encounter> _pending = new();
    /// <summary>Fights that ended before this are not listed.</summary>
    DateTime _since;
    List<MobStat>? _mobs;
    List<ZoneProgress>? _zones;
    List<TrendPoint>? _trend;
    string _notice = "";
    DateTime _noticeUntil;

    public MainWindow()
    {
        InitializeComponent();
        EncounterGrid.ItemsSource = _encounters;
        AbilityColumns(DamageAbilityGrid, "DPS");
        AbilityColumns(TakenAbilityGrid, "DPS");
        AbilityColumns(HealAbilityGrid, "HPS");
        FolderBox.Text = _settings.Folder.Length > 0 ? _settings.Folder
            : DefaultFolders.FirstOrDefault(Directory.Exists) ?? "";
        SinceBox.SelectedIndex = Math.Clamp(_settings.Since, 0, SinceBox.Items.Count - 1);
        CombinePets.IsChecked = _settings.CombinePets;
        HideNames.IsChecked = _settings.HideNames;
        ByGroup.IsChecked = _settings.ByGroup;
        NamesTypeColumn.ItemsSource = Enum.GetNames<IdentityType>();
        NamesClassColumn.ItemsSource = new[] { "" }.Concat(SpellClasses.Names.Order()).ToArray();
        var num = (Style)FindResource("Num");
        var numHeader = (Style)FindResource("NumHeader");
        foreach (var grid in Grids(this))
        {
            GridExport.Attach(grid, Notify);
            // Number columns are right-aligned, so their headers are too.
            foreach (var col in grid.Columns)
                if (col is DataGridTextColumn { ElementStyle: var st } && ReferenceEquals(st, num)) col.HeaderStyle = numHeader;
        }
        _timer.Tick += (_, _) => Refresh(force: false);
        _timer.Start();
        Closed += (_, _) => { _session?.Dispose(); _meter?.Close(); };
        if (Directory.Exists(FolderBox.Text)) Loaded += (_, _) => StartSession();
        var args = Environment.GetCommandLineArgs();
        int snap = Array.IndexOf(args, "--snapshot");
        if (snap > 0 && snap + 1 < args.Length) Loaded += async (_, _) => await Snapshot(args[snap + 1]);
    }

    /// <summary>
    /// "EQParser.exe --snapshot folder": waits for the logs to load, saves a picture of every tab into the folder
    /// and closes. For checking the screens without anyone clicking through them.
    /// </summary>
    async Task Snapshot(string folder)
    {
        Directory.CreateDirectory(folder);
        for (int i = 0; i < 600 && _session is not { Live: true }; i++) await Task.Delay(100);
        for (int tab = 0; tab < Tabs.Items.Count; tab++)
        {
            Tabs.SelectedIndex = tab;
            Refresh(force: true);
            await Task.Delay(400);
            var root = (FrameworkElement)Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x21, 0x24)), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            }
            bmp.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var fs = File.Create(Path.Combine(folder, $"tab{tab}.png"));
            enc.Save(fs);
        }
        Close();
    }

    static IEnumerable<DataGrid> Grids(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is DataGrid g) yield return g;
            else foreach (var inner in Grids(child)) yield return inner;
        }
    }

    void Notify(string text)
    {
        _notice = text;
        _noticeUntil = DateTime.Now.AddSeconds(5);
        StatusText.Text = text;
    }

    static void AbilityColumns(DataGrid g, string rate)
    {
        var num = (Style)Application.Current.Resources["Num"];
        void Col(string header, string path, string? fmt, double width)
        {
            var b = new System.Windows.Data.Binding(path) { StringFormat = fmt };
            g.Columns.Add(new DataGridTextColumn
            {
                Header = header, Binding = b, Width = width,
                ElementStyle = fmt == null ? null : num,
            });
        }
        g.Columns.Add(new DataGridTextColumn { Header = "Ability", Binding = new System.Windows.Data.Binding("Name"), Width = 230 });
        Col("Total", "Total", "N0", 80);
        Col(rate, "PerSecond", "N0", 70);
        Col("%", "Pct", "F1", 55);
        Col("Hits", "Hits", "N0", 60);
        Col("Misses", "Misses", "N0", 65);
        Col("Hit %", "HitPct", "F0", 60);
        Col("Avg", "Avg", "N0", 62);
        Col("Min", "MinOrZero", "N0", 62);
        Col("Max", "Max", "N0", 62);
        Col("Crit %", "CritPct", "F0", 60);
        g.Columns.Add(new DataGridTextColumn { Header = "Specials", Binding = new System.Windows.Data.Binding("SpecialsText"), Width = 300 });
    }

    // ---- session ----

    DateTime? SinceTime() => SinceBox.SelectedIndex switch
    {
        0 => DateTime.Now.AddHours(-1),
        1 => DateTime.Now.AddHours(-6),
        2 => DateTime.Now.AddHours(-24),
        3 => DateTime.Now.AddDays(-3),
        4 => null,
        _ => DateTime.Now,
    };

    static string AppFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EQParser");

    void StartSession(bool reread = false)
    {
        var folder = FolderBox.Text.Trim();
        if (!Directory.Exists(folder)) { StatusText.Text = "Log folder not found."; return; }
        _settings.Folder = folder;
        _settings.Since = SinceBox.SelectedIndex;
        _settings.CombinePets = CombinePets.IsChecked == true;
        _settings.Save();

        _session?.Dispose();
        _encounters.Clear();
        _pending.Clear();
        _seen = 0;
        _report = null;
        _mobs = null;
        _zones = null;
        _trend = null;
        ShowReport();
        var since = SinceTime();
        _since = since ?? DateTime.MinValue;
        var store = FightStore.PathFor(AppFolder, folder);
        if (reread)
        {
            try { File.Delete(store); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _session = new LogSession(folder, since) { StorePath = store };
        foreach (var (name, id) in _settings.Identities) _session.Tracker.Registry.SetIdentity(name, id);
        _session.Changed += () => _dirty = true;
        _session.Start();
        StartButton.Content = "Restart";
    }

    void Start_Click(object sender, RoutedEventArgs e) => StartSession();

    void Reread_Click(object sender, RoutedEventArgs e) => StartSession(reread: true);

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "EverQuest Logs folder", InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : null };
        if (dlg.ShowDialog(this) == true) { FolderBox.Text = dlg.FolderName; StartSession(); }
    }

    void Option_Click(object sender, RoutedEventArgs e)
    {
        _settings.CombinePets = CombinePets.IsChecked == true;
        _settings.HideNames = HideNames.IsChecked == true;
        _settings.ByGroup = ByGroup.IsChecked == true;
        _settings.Save();
        Refresh(force: true);
    }

    void Meter_Click(object sender, RoutedEventArgs e)
    {
        if (_meter == null)
        {
            _meter = new MeterWindow { Owner = this };
            _meter.Closed += (_, _) => _meter = null;
            _meter.Show();
            Refresh(force: true);
        }
        else _meter.Activate();
    }

    // ---- refresh ----

    void Refresh(bool force)
    {
        var s = _session;
        if (s == null) return;
        bool changed = _dirty;
        _dirty = false;
        StatusText.Text = DateTime.Now < _noticeUntil ? _notice
            : $"{s.Status}   ·   {s.LogCount} logs   ·   {s.LinesParsed:N0} lines read   ·   {s.Merger.Duplicates:N0} duplicate lines merged"
              + (s.Resumed ? "   ·   earlier fights loaded from the saved copy" : "");
        if (!changed && !force) return;

        var selected = EncounterGrid.SelectedItems.Cast<EncounterRow>().Select(x => x.Encounter).OrderBy(x => x.Start).ToList();
        bool follow = FollowLive.IsChecked == true;
        EncounterReport? liveReport = null;

        lock (s.Tracker.SyncRoot)
        {
            var list = s.Tracker.Encounters;
            // The newest few can still grow; older ones are final.
            for (int i = Math.Max(0, _encounters.Count - 3); i < _encounters.Count; i++) _encounters[i].Update();

            // List a fight once the group has done damage in it. One that was passed by and is still
            // empty (a stray hit from something nobody fought) is never listed.
            for (; _seen < list.Count; _seen++) _pending.Add(list[_seen]);
            var newest = list.Count > 0 ? list[^1] : null;
            _pending.RemoveAll(enc =>
            {
                if (enc.End < _since && enc != newest) return true;   // saved from an earlier run, before the chosen time
                if (enc.DamageDealt == 0) return enc != newest;
                var row = new EncounterRow { Encounter = enc };
                row.Update();
                int at = _encounters.Count;
                while (at > 0 && _encounters[at - 1].Encounter.Id > enc.Id) at--;
                _encounters.Insert(at, row);
                return true;
            });

            if (follow && _encounters.Count > 0) selected = [_encounters[^1].Encounter];
            var mask = HideNames.IsChecked == true ? new NameMask(s.Tracker.Registry) : null;
            bool pets = CombinePets.IsChecked == true, groups = ByGroup.IsChecked == true;
            if (selected.Count > 0)
                _report = Stats.Build(selected, s.Tracker.Registry, pets, mask, groups);
            if (Tabs.SelectedItem == MobTab) _mobs = MobHistory.Build(list, _since);
            if (Tabs.SelectedItem == ZoneTab) _zones = Progress.Build(s.Tracker.Gains, _since, mask);
            if (Tabs.SelectedItem == TrendTab)
                _trend = Trends.Build(_encounters.Select(x => x.Encounter), s.Tracker.Registry, pets, mask, groups);
            if (_meter != null && _encounters.Count > 0)
            {
                var last = _encounters[^1].Encounter;
                liveReport = selected.Count == 1 && selected[0] == last ? _report : Stats.Build([last], s.Tracker.Registry, true, mask, groups);
            }
        }

        if (follow && _encounters.Count > 0 && !OnlyNewestSelected)
        {
            _selectingProgrammatically = true;
            EncounterGrid.SelectedItems.Clear();
            EncounterGrid.SelectedItem = _encounters[^1];
            EncounterGrid.ScrollIntoView(_encounters[^1]);
            _selectingProgrammatically = false;
        }
        ShowReport();
        ShowSession();
        if (_meter != null && liveReport != null) _meter.Show(liveReport, ColorOf);
    }

    bool OnlyNewestSelected => _encounters.Count > 0 && EncounterGrid.SelectedItems.Count == 1
                               && EncounterGrid.SelectedItem == _encounters[^1];

    void Encounter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectingProgrammatically || EncounterGrid.SelectedItems.Count == 0) return;
        if (!OnlyNewestSelected) FollowLive.IsChecked = false;   // the user picked other fights: stop jumping to the newest
        Refresh(force: true);
    }

    void Copy_Click(object sender, RoutedEventArgs e)
    {
        var r = _report;
        if (r == null) return;
        var players = r.Damage.Take(8).Select((a, i) => $"{i + 1}. {a.Name} {a.Total:N0} @{a.PerSecond:N0} ({a.Pct:F0}%)");
        string text = $"{r.Title} in {r.Seconds}s: {r.TotalDamage:N0} @{r.TotalDamage / (double)r.Seconds:N0} DPS | " + string.Join(" | ", players);
        try
        {
            Clipboard.SetText(text);
            _notice = "Copied: " + text;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            _notice = "Could not copy: the clipboard is in use by another program. Try again.";
        }
        _noticeUntil = DateTime.Now.AddSeconds(5);
        StatusText.Text = _notice;
    }

    /// <summary>Replaces a grid's rows but keeps the column the user sorted by.</summary>
    static void SetItems(DataGrid grid, System.Collections.IEnumerable? items)
    {
        var sorts = grid.Items.SortDescriptions.ToArray();
        var directions = grid.Columns.Select(c => c.SortDirection).ToArray();
        grid.ItemsSource = items;
        foreach (var sd in sorts) grid.Items.SortDescriptions.Add(sd);
        for (int i = 0; i < directions.Length; i++) grid.Columns[i].SortDirection = directions[i];
    }

    Color ColorOf(string name)
    {
        if (!_colors.TryGetValue(name, out var c)) _colors[name] = c = Palette[_colors.Count % Palette.Length];
        return c;
    }

    void ShowReport()
    {
        var r = _report;
        if (r == null)
        {
            HeaderText.Text = _session == null ? "Pick your log folder and press Start" : "Waiting for a fight...";
            SubHeaderText.Text = "";
            DamageGrid.ItemsSource = TakenGrid.ItemsSource = HealGrid.ItemsSource = null;
            DamageAbilityGrid.ItemsSource = TakenAbilityGrid.ItemsSource = HealAbilityGrid.ItemsSource = null;
            CasterGrid.ItemsSource = SpellGrid.ItemsSource = DeathGrid.ItemsSource = DeathLineGrid.ItemsSource = null;
            Chart.SetData([], 1, [], Smoothing, null, []);
            BuffView.SetData([], 1, ColorOf);
            return;
        }
        HeaderText.Text = r.Title;
        var kills = r.Deaths.Count(d => !d.Friendly);
        var died = r.Deaths.Where(d => d.Friendly).Select(d => d.Name).ToList();
        string length = r.Seconds >= 120 ? $"{r.Seconds / 60}m {r.Seconds % 60}s of fighting" : $"{r.Seconds}s";
        SubHeaderText.Text = $"{r.Start:ddd MMM d  HH:mm:ss}   ·   {length}   ·   {r.Zone}   ·   "
            + $"dealt {r.TotalDamage:N0} ({r.TotalDamage / (double)r.Seconds:N0} DPS)   ·   taken {r.TotalTaken:N0}   ·   healed {r.TotalHealing:N0}   ·   "
            + $"{kills} killed" + (died.Count > 0 ? "   ·   died: " + string.Join(", ", died) : "");

        Fill(DamageGrid, DamageAbilityGrid, r.Damage);
        Fill(TakenGrid, TakenAbilityGrid, r.Taken);
        Fill(HealGrid, HealAbilityGrid, r.Healing);
        FillKeyed(CasterGrid, r.Casters, c => c.Name);
        FillKeyed(DeathGrid, r.DeathInfos, d => $"{d.Name} {d.Time.Ticks}");
        if (Tabs.SelectedItem == ChartTab) UpdateChart();
        BuffView.SetData(r.Buffs, r.Seconds, ColorOf);
    }

    /// <summary>The two tabs that cover the whole loaded time instead of the selected fights.</summary>
    void ShowSession()
    {
        if (Tabs.SelectedItem == TrendTab && _trend != null) TrendView.SetData(_trend, ColorOf, TrendSmoothing);
        if (Tabs.SelectedItem == MobTab && _mobs != null)
        {
            string? keep = MobGrid.SelectedItem is MobStat m ? m.Name + m.Zone : null;
            SetItems(MobGrid, _mobs);
            MobGrid.SelectedItem = _mobs.FirstOrDefault(x => x.Name + x.Zone == keep);
        }
        if (Tabs.SelectedItem == ZoneTab && _zones != null) FillKeyed(ZoneGrid, _zones, z => z.Zone);
    }

    /// <summary>Fills a grid and keeps the same row selected (the first one if it is gone), which fills its detail grid.</summary>
    void FillKeyed<T>(DataGrid grid, List<T> rows, Func<T, string> key) where T : class
    {
        string? keep = grid.SelectedItem is T old ? key(old) : null;
        SetItems(grid, rows);
        grid.SelectedItem = rows.FirstOrDefault(x => key(x) == keep) ?? rows.FirstOrDefault();
        ShowDetail(grid);
    }

    void ShowDetail(DataGrid grid)
    {
        switch (grid.SelectedItem)
        {
            case CasterStat c: SetItems(SpellGrid, c.Spells); break;
            case DeathInfo d: SetItems(DeathLineGrid, d.Lines); break;
            case ZoneProgress z: SetItems(ZoneCharGrid, z.Characters); SetItems(LootGrid, z.Loot); break;
            case null when grid == CasterGrid: SpellGrid.ItemsSource = null; break;
            case null when grid == DeathGrid: DeathLineGrid.ItemsSource = null; break;
            case null when grid == ZoneGrid: ZoneCharGrid.ItemsSource = LootGrid.ItemsSource = null; break;
        }
    }

    void Detail_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowDetail((DataGrid)sender);

    void ChartOption_Click(object sender, RoutedEventArgs e) => UpdateChart();

    void UpdateChart()
    {
        var r = _report;
        if (r == null) return;
        var series = r.Damage.Where(a => r.Timeline.ContainsKey(a.Name))
            .Select(a => new ChartSeries(a.Name, r.Timeline[a.Name], ColorOf(a.Name))).ToList();
        var marks = ShowCasts.IsChecked == true
            ? r.CastMarks.Select(c => new ChartMark(c.Second, $"{c.Caster}: {c.Spell}", ColorOf(c.Caster))).ToList()
            : [];
        Chart.SetData(series, r.Seconds, r.Deaths, Smoothing, ShowTaken.IsChecked == true ? r.TakenTimeline : null, marks);
    }

    int Smoothing => SmoothBox.SelectedItem is ComboBoxItem { Tag: string t } ? int.Parse(t) : 5;

    void Fill(DataGrid grid, DataGrid detail, List<ActorStat> stats)
    {
        string? keep = (grid.SelectedItem as ActorRow)?.Name;
        double max = stats.Count == 0 ? 1 : Math.Max(1, stats.Max(a => a.Total));
        var rows = stats.Select(a => new ActorRow
        {
            Stat = a, Bar = new SolidColorBrush(ColorOf(a.Name)), BarWidth = 220.0 * a.Total / max,
        }).ToList();
        SetItems(grid, rows);
        var sel = rows.FirstOrDefault(x => x.Name == keep) ?? rows.FirstOrDefault();
        grid.SelectedItem = sel;
        SetItems(detail, sel?.Stat.Abilities);
    }

    void Actor_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var grid = (DataGrid)sender;
        var detail = grid == DamageGrid ? DamageAbilityGrid : grid == TakenGrid ? TakenAbilityGrid : HealAbilityGrid;
        SetItems(detail, (grid.SelectedItem as ActorRow)?.Stat.Abilities);
    }

    void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs) return;
        if (Tabs.SelectedItem == ChartTab) UpdateChart();
        if (Tabs.SelectedItem == MobTab || Tabs.SelectedItem == ZoneTab || Tabs.SelectedItem == TrendTab) Refresh(force: true);
        if (Tabs.SelectedItem == NamesTab) FillNames();
    }

    int TrendSmoothing => TrendSmoothBox.SelectedItem is ComboBoxItem { Tag: string t } ? int.Parse(t) : 5;

    void TrendSmooth_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && _trend != null) TrendView.SetData(_trend, ColorOf, TrendSmoothing);
    }

    // ---- names ----

    /// <summary>Lists everyone on our side, every name with a correction, and mobs whose name looks like a player's.</summary>
    void FillNames()
    {
        var s = _session;
        if (s == null) return;
        var rows = new List<IdentityRow>();
        lock (s.Tracker.SyncRoot)
        {
            var reg = s.Tracker.Registry;
            var names = new SortedSet<string>(reg.Players.Concat(reg.Allies).Concat(reg.Pets.Keys).Concat(reg.Identities.Keys), StringComparer.Ordinal);
            foreach (var enc in s.Tracker.Encounters)
                foreach (var f in enc.Fights)
                    if (EntityRegistry.LooksLikePlayer(f.Npc)) names.Add(f.Npc);
            foreach (var name in names)
            {
                reg.Identities.TryGetValue(name, out var id);
                rows.Add(new IdentityRow
                {
                    Name = name,
                    Seen = reg.Players.Contains(name) ? "Your character" : reg.Pets.TryGetValue(name, out var owner) ? "Pet of " + owner
                         : reg.Allies.Contains(name) ? "Player" : "Mob",
                    ClassSeen = reg.Classes.TryGetValue(name, out var c) ? c.Level > 0 ? $"{c.Level} {c.Class}" : c.Class : "",
                    Type = (id?.Type ?? IdentityType.Auto).ToString(), Class = id?.Class ?? "", Owner = id?.Owner ?? "", Group = id?.Group ?? "",
                });
            }
        }
        NamesGrid.ItemsSource = rows;
    }

    void Names_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        // The row gets the new value after this event: apply once it has.
        if (e.EditAction == DataGridEditAction.Commit && e.Row.Item is IdentityRow row)
            Dispatcher.BeginInvoke(() => ApplyIdentity(row), DispatcherPriority.Background);
    }

    void ApplyIdentity(IdentityRow row)
    {
        var id = new Identity
        {
            Type = Enum.TryParse<IdentityType>(row.Type, out var t) ? t : IdentityType.Auto,
            Class = row.Class ?? "", Owner = (row.Owner ?? "").Trim(), Group = (row.Group ?? "").Trim(),
        };
        if (id.IsEmpty) _settings.Identities.Remove(row.Name);
        else _settings.Identities[row.Name] = id;
        _settings.Save();
        if (_session is { } s)
            lock (s.Tracker.SyncRoot) s.Tracker.Registry.SetIdentity(row.Name, id);
        Refresh(force: true);
    }

    void Smooth_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) UpdateChart();
    }
}
