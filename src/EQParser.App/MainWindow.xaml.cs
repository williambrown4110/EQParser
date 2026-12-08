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
    public long Total => Stat.Total;
    public double PerSecond => Stat.PerSecond;
    public double Pct => Stat.Pct;
    public int Hits => Stat.Hits;
    public double HitPct => Stat.HitPct;
    public double CritPct => Stat.CritPct;
    public long Max => Stat.Max;
    public long Overheal => Stat.Overheal;
    public string AvoidedText => string.Join("  ", Stat.Avoided.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}"));
    public required Brush Bar { get; init; }
    public double BarWidth { get; init; }
}

sealed class Settings
{
    public string Folder { get; set; } = "";
    public int Since { get; set; } = 1;
    public bool CombinePets { get; set; } = true;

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

    public MainWindow()
    {
        InitializeComponent();
        EncounterGrid.ItemsSource = _encounters;
        foreach (var g in new[] { DamageAbilityGrid, TakenAbilityGrid, HealAbilityGrid }) AbilityColumns(g);
        FolderBox.Text = _settings.Folder.Length > 0 ? _settings.Folder
            : DefaultFolders.FirstOrDefault(Directory.Exists) ?? "";
        SinceBox.SelectedIndex = Math.Clamp(_settings.Since, 0, SinceBox.Items.Count - 1);
        CombinePets.IsChecked = _settings.CombinePets;
        _timer.Tick += (_, _) => Refresh(force: false);
        _timer.Start();
        Closed += (_, _) => { _session?.Dispose(); _meter?.Close(); };
        if (Directory.Exists(FolderBox.Text)) Loaded += (_, _) => StartSession();
    }

    static void AbilityColumns(DataGrid g)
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
        g.Columns.Add(new DataGridTextColumn { Header = "Ability", Binding = new System.Windows.Data.Binding("Name"), Width = 320 });
        Col("Total", "Total", "N0", 90);
        Col("%", "Pct", "F1", 55);
        Col("Hits", "Hits", "N0", 60);
        Col("Misses", "Misses", "N0", 65);
        Col("Hit %", "HitPct", "F0", 60);
        Col("Avg", "Avg", "N0", 70);
        Col("Min", "MinOrZero", "N0", 70);
        Col("Max", "Max", "N0", 70);
        Col("Crit %", "CritPct", "F0", 60);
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

    void StartSession()
    {
        var folder = FolderBox.Text.Trim();
        if (!Directory.Exists(folder)) { StatusText.Text = "Log folder not found."; return; }
        _settings.Folder = folder;
        _settings.Since = SinceBox.SelectedIndex;
        _settings.CombinePets = CombinePets.IsChecked == true;
        _settings.Save();

        _session?.Dispose();
        _encounters.Clear();
        _report = null;
        ShowReport();
        _session = new LogSession(folder, SinceTime());
        _session.Changed += () => _dirty = true;
        _session.Start();
        StartButton.Content = "Restart";
    }

    void Start_Click(object sender, RoutedEventArgs e) => StartSession();

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "EverQuest Logs folder", InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : null };
        if (dlg.ShowDialog(this) == true) { FolderBox.Text = dlg.FolderName; StartSession(); }
    }

    void Option_Click(object sender, RoutedEventArgs e)
    {
        _settings.CombinePets = CombinePets.IsChecked == true;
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
        StatusText.Text = $"{s.Status}   ·   {s.Logs.Count} logs   ·   {s.LinesParsed:N0} lines read   ·   {s.Merger.Duplicates:N0} duplicate lines merged";
        if (!changed && !force) return;

        Encounter? selected = (EncounterGrid.SelectedItem as EncounterRow)?.Encounter;
        bool follow = FollowLive.IsChecked == true;
        EncounterReport? liveReport = null;

        lock (s.Tracker.SyncRoot)
        {
            var list = s.Tracker.Encounters;
            // The newest few can still grow; older ones are final.
            for (int i = Math.Max(0, _encounters.Count - 3); i < _encounters.Count; i++) _encounters[i].Update();
            for (int i = _encounters.Count; i < list.Count; i++)
            {
                var row = new EncounterRow { Encounter = list[i] };
                row.Update();
                _encounters.Add(row);
            }
            if (follow && list.Count > 0) selected = list[^1];
            if (selected != null)
                _report = Stats.Build(selected, selected.Events, s.Tracker.Registry, CombinePets.IsChecked == true);
            if (_meter != null && list.Count > 0)
                liveReport = list[^1] == selected ? _report : Stats.Build(list[^1], list[^1].Events, s.Tracker.Registry, true);
        }

        if (follow && _encounters.Count > 0 && EncounterGrid.SelectedItem != _encounters[^1])
        {
            _selectingProgrammatically = true;
            EncounterGrid.SelectedItem = _encounters[^1];
            EncounterGrid.ScrollIntoView(_encounters[^1]);
            _selectingProgrammatically = false;
        }
        ShowReport();
        if (_meter != null && liveReport != null) _meter.Show(liveReport, ColorOf);
    }

    void Encounter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectingProgrammatically) return;
        if (EncounterGrid.SelectedItem is EncounterRow row && _encounters.Count > 0 && row != _encounters[^1])
            FollowLive.IsChecked = false;   // the user picked an old fight: stop jumping to the newest
        Refresh(force: true);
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
            Chart.SetData([], 1, [], Smoothing);
            return;
        }
        var enc = r.Encounter;
        HeaderText.Text = enc.Title;
        var kills = r.Deaths.Count(d => !d.Friendly);
        var died = r.Deaths.Where(d => d.Friendly).Select(d => d.Name).ToList();
        SubHeaderText.Text = $"{enc.Start:ddd MMM d  HH:mm:ss}   ·   {r.Seconds}s   ·   {enc.Zone}   ·   "
            + $"dealt {r.TotalDamage:N0} ({r.TotalDamage / (double)r.Seconds:N0} DPS)   ·   taken {r.TotalTaken:N0}   ·   healed {r.TotalHealing:N0}   ·   "
            + $"{kills} killed" + (died.Count > 0 ? "   ·   died: " + string.Join(", ", died) : "");

        Fill(DamageGrid, DamageAbilityGrid, r.Damage);
        Fill(TakenGrid, TakenAbilityGrid, r.Taken);
        Fill(HealGrid, HealAbilityGrid, r.Healing);
        if (Tabs.SelectedIndex == 1) UpdateChart();
    }

    void UpdateChart()
    {
        var r = _report;
        if (r == null) return;
        var series = r.Damage.Where(a => r.Timeline.ContainsKey(a.Name))
            .Select(a => new ChartSeries(a.Name, r.Timeline[a.Name], ColorOf(a.Name))).ToList();
        Chart.SetData(series, r.Seconds, r.Deaths, Smoothing);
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
        grid.ItemsSource = rows;
        var sel = rows.FirstOrDefault(x => x.Name == keep) ?? rows.FirstOrDefault();
        grid.SelectedItem = sel;
        detail.ItemsSource = sel?.Stat.Abilities;
    }

    void Actor_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var grid = (DataGrid)sender;
        var detail = grid == DamageGrid ? DamageAbilityGrid : grid == TakenGrid ? TakenAbilityGrid : HealAbilityGrid;
        detail.ItemsSource = (grid.SelectedItem as ActorRow)?.Stat.Abilities;
    }

    void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source == Tabs && Tabs.SelectedIndex == 1) UpdateChart();
    }

    void Smooth_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) UpdateChart();
    }
}
