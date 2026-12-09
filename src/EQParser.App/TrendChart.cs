using System.Globalization;
using System.Windows;
using System.Windows.Media;
using EQParser.Core;

namespace EQParser.App;

/// <summary>Brushes and helpers the hand-drawn charts share.</summary>
static class ChartKit
{
    public static readonly Brush Background = new SolidColorBrush(Color.FromRgb(0x20, 0x21, 0x24));
    public static readonly Brush Text = new SolidColorBrush(Color.FromRgb(0xC8, 0xCC, 0xD2));
    public static readonly Brush Tip = new SolidColorBrush(Color.FromArgb(0xEE, 0x25, 0x27, 0x2B));
    public static readonly Pen GridPen = new(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), 1);
    public static readonly Pen AxisPen = new(new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), 1);
    static readonly Typeface Face = new("Segoe UI");

    public static FormattedText Label(string s, double size = 11, Brush? brush = null) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, brush ?? Text, 1.0);

    public static double NiceStep(double range, int target)
    {
        double raw = range / target, mag = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(raw, 1e-9))));
        double n = raw / mag;
        return (n < 1.5 ? 1 : n < 3 ? 2 : n < 7 ? 5 : 10) * mag;
    }

    public static string Time(int s) => $"{s / 60}:{s % 60:00}";

    /// <summary>A box of text lines beside the hover line.</summary>
    public static void TipBox(DrawingContext dc, List<(string Text, Brush Brush)> lines, double x, Rect plot)
    {
        var texts = lines.Select(l => Label(l.Text, 12, l.Brush)).ToList();
        double bw = texts.Max(t => t.Width) + 16, bh = texts.Sum(t => t.Height) + 10;
        double bx = x + 12 + bw > plot.Right ? Math.Max(2, x - 12 - bw) : x + 12;
        dc.DrawRoundedRectangle(Tip, AxisPen, new Rect(bx, plot.Top + 6, bw, bh), 4, 4);
        double ty = plot.Top + 11;
        foreach (var t in texts) { dc.DrawText(t, new Point(bx + 8, ty)); ty += t.Height; }
    }
}

/// <summary>Each character's DPS fight by fight: one point per fight, oldest on the left.</summary>
public sealed class TrendChart : FrameworkElement
{
    const double Left = 64, Right = 190, Top = 14, Bottom = 28;
    const int MaxSeries = 10;

    IReadOnlyList<TrendPoint> _points = [];
    List<(string Name, Color Color, double[] Raw, double[] Smooth)> _series = [];
    double? _hoverX;

    public TrendChart()
    {
        ClipToBounds = true;
        MouseMove += (_, e) => { _hoverX = e.GetPosition(this).X; InvalidateVisual(); };
        MouseLeave += (_, _) => { _hoverX = null; InvalidateVisual(); };
    }

    /// <param name="smoothing">How many fights each point averages over (1 = none).</param>
    public void SetData(IReadOnlyList<TrendPoint> points, Func<string, Color> colorOf, int smoothing)
    {
        _points = points;
        var names = points.SelectMany(p => p.Dps).GroupBy(kv => kv.Key).Select(g => (Name: g.Key, Sum: g.Sum(kv => kv.Value)))
            .OrderByDescending(x => x.Sum).Take(MaxSeries).Select(x => x.Name);
        _series = names.Select(n =>
        {
            var raw = points.Select(p => p.Dps.GetValueOrDefault(n)).ToArray();
            return (n, colorOf(n), raw, Smooth(raw, Math.Max(1, smoothing)));
        }).ToList();
        InvalidateVisual();
    }

    /// <summary>Average of each fight and the ones before it, <paramref name="w"/> fights in all.</summary>
    static double[] Smooth(double[] v, int w)
    {
        var r = new double[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            int a = Math.Max(0, i - w + 1);
            double sum = 0;
            for (int j = a; j <= i; j++) sum += v[j];
            r[i] = sum / (i - a + 1);
        }
        return r;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(ChartKit.Background, null, new Rect(0, 0, w, h));
        var plot = new Rect(Left, Top, Math.Max(10, w - Left - Right), Math.Max(10, h - Top - Bottom));
        int n = _points.Count;
        if (n == 0 || _series.Count == 0)
        {
            dc.DrawText(ChartKit.Label("No fights loaded yet.", 13), new Point(plot.Left + 10, plot.Top + 10));
            return;
        }

        double maxY = Math.Max(1, _series.Max(s => s.Smooth.Max())) * 1.1;
        double X(double i) => plot.Left + plot.Width * (n <= 1 ? 0.5 : i / (n - 1));
        double Y(double v) => plot.Bottom - plot.Height * v / maxY;

        double yStep = ChartKit.NiceStep(maxY, 5);
        for (double v = 0; v <= maxY; v += yStep)
        {
            dc.DrawLine(ChartKit.GridPen, new Point(plot.Left, Y(v)), new Point(plot.Right, Y(v)));
            var t = ChartKit.Label(v.ToString("N0"));
            dc.DrawText(t, new Point(plot.Left - t.Width - 8, Y(v) - t.Height / 2));
        }
        int xStep = Math.Max(1, (int)Math.Ceiling(n / Math.Max(1, plot.Width / 70)));
        for (int i = 0; i < n; i += xStep)
        {
            var t = ChartKit.Label(_points[i].Start.ToString("HH:mm"));
            dc.DrawText(t, new Point(X(i) - t.Width / 2, plot.Bottom + 6));
        }
        dc.DrawLine(ChartKit.AxisPen, plot.BottomLeft, plot.BottomRight);

        foreach (var s in _series)
        {
            var brush = new SolidColorBrush(s.Color);
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(X(0), Y(s.Smooth[0])), false, false);
                for (int i = 1; i < n; i++) g.LineTo(new Point(X(i), Y(s.Smooth[i])), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(brush, 2) { LineJoin = PenLineJoin.Round }, geo);
            if (n <= 80)
                for (int i = 0; i < n; i++) dc.DrawEllipse(brush, null, new Point(X(i), Y(s.Smooth[i])), 2.5, 2.5);
        }

        // Legend: name and plain average over the fights shown.
        double ly = plot.Top;
        foreach (var s in _series)
        {
            dc.DrawRectangle(new SolidColorBrush(s.Color), null, new Rect(plot.Right + 14, ly + 4, 10, 10));
            dc.DrawText(ChartKit.Label($"{s.Name}  {s.Raw.Average():N0}"), new Point(plot.Right + 30, ly));
            ly += 18;
        }

        if (_hoverX is double hx && hx >= plot.Left && hx <= plot.Right)
        {
            int i = Math.Clamp((int)Math.Round((hx - plot.Left) / plot.Width * Math.Max(1, n - 1)), 0, n - 1);
            double x = X(i);
            dc.DrawLine(ChartKit.AxisPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            var p = _points[i];
            var lines = new List<(string, Brush)>
            {
                ($"{p.Start:ddd HH:mm:ss}   {p.Title}", ChartKit.Text),
                ($"{p.Seconds}s   ·   {p.Total:N0} DPS in this fight", ChartKit.Text),
            };
            lines.AddRange(_series.Where(s => s.Raw[i] > 0).OrderByDescending(s => s.Raw[i])
                .Select(s => ($"{s.Name}: {s.Raw[i]:N0}", (Brush)new SolidColorBrush(s.Color))));
            ChartKit.TipBox(dc, lines, x, plot);
        }
    }
}

/// <summary>Bars showing when each lasting spell or discipline was up during the fight: one row per caster and spell.</summary>
public sealed class BuffChart : FrameworkElement
{
    const double Left = 300, Right = 20, Top = 26, RowHeight = 20;

    List<(string Caster, string Spell, Color Color, List<BuffBar> Bars)> _rows = [];
    int _seconds = 1;
    Point? _hover;

    public BuffChart()
    {
        ClipToBounds = true;
        MouseMove += (_, e) => { _hover = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { _hover = null; InvalidateVisual(); };
    }

    public void SetData(IReadOnlyList<BuffBar> bars, int seconds, Func<string, Color> colorOf)
    {
        _seconds = Math.Max(1, seconds);
        _rows = bars.GroupBy(b => (b.Caster, b.Spell))
            .Select(g => (g.Key.Caster, g.Key.Spell, colorOf(g.Key.Caster), g.OrderBy(b => b.Start).ToList()))
            .OrderBy(r => r.Caster, StringComparer.Ordinal).ThenBy(r => r.Item4[0].Start).ToList();
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 800 : available.Width, Top + Math.Max(1, _rows.Count) * RowHeight + 12);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(ChartKit.Background, null, new Rect(0, 0, w, h));
        var plot = new Rect(Left, Top, Math.Max(10, w - Left - Right), Math.Max(10, h - Top - 8));
        if (_rows.Count == 0)
        {
            dc.DrawText(ChartKit.Label("No lasting spells or disciplines were used in this fight.", 13), new Point(12, 10));
            return;
        }
        double X(double sec) => plot.Left + plot.Width * sec / _seconds;

        double xStep = Math.Max(1, ChartKit.NiceStep(_seconds, 8));
        for (double s = 0; s <= _seconds; s += xStep)
        {
            dc.DrawLine(ChartKit.GridPen, new Point(X(s), plot.Top), new Point(X(s), plot.Bottom));
            var t = ChartKit.Label(ChartKit.Time((int)s));
            dc.DrawText(t, new Point(X(s) - t.Width / 2, 6));
        }

        (string Caster, string Spell, BuffBar Bar)? over = null;
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            double y = plot.Top + i * RowHeight;
            var brush = new SolidColorBrush(row.Color);
            var name = ChartKit.Label($"{row.Caster}: {row.Spell}", 12, brush);
            name.MaxTextWidth = Left - 16;
            name.MaxLineCount = 1;
            name.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(name, new Point(8, y + 2));
            foreach (var b in row.Bars)
            {
                var rect = new Rect(X(b.Start), y + 4, Math.Max(2, X(b.End) - X(b.Start)), RowHeight - 8);
                dc.DrawRoundedRectangle(new SolidColorBrush(row.Color) { Opacity = 0.75 }, null, rect, 2, 2);
                if (_hover is Point p && rect.Contains(p)) over = (row.Caster, row.Spell, b);
            }
        }

        if (over is var (caster, spell, bar) && _hover is Point at)
            ChartKit.TipBox(dc, [($"{caster}: {spell}", ChartKit.Text), ($"up from {ChartKit.Time(bar.Start)} to {ChartKit.Time(bar.End)}", ChartKit.Text)],
                at.X, new Rect(plot.Left, Math.Max(0, at.Y - 20), plot.Width, 10));
    }
}
