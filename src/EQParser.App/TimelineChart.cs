using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using EQParser.Core;

namespace EQParser.App;

public sealed record ChartSeries(string Name, long[] PerSecond, Color Color);

/// <summary>DPS-over-time line chart, drawn directly so the app needs no chart package.</summary>
public sealed class TimelineChart : FrameworkElement
{
    const double Left = 64, Right = 170, Top = 14, Bottom = 28;

    IReadOnlyList<ChartSeries> _series = [];
    IReadOnlyList<DeathMark> _deaths = [];
    double[][] _smoothed = [];
    int _seconds = 1;
    double? _hoverX;

    static readonly Brush Background = new SolidColorBrush(Color.FromRgb(0x20, 0x21, 0x24));
    static readonly Brush Axis = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF));
    static readonly Brush GridBrush = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    static readonly Brush Text = new SolidColorBrush(Color.FromRgb(0xC8, 0xCC, 0xD2));
    static readonly Brush Tip = new SolidColorBrush(Color.FromArgb(0xEE, 0x25, 0x27, 0x2B));
    static readonly Pen GridPen = new(GridBrush, 1);
    static readonly Pen AxisPen = new(Axis, 1);
    static readonly Pen HoverPen = new(Axis, 1);
    static readonly Pen KillPen = new(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), 1) { DashStyle = DashStyles.Dash };
    static readonly Pen DeathPen = new(new SolidColorBrush(Color.FromRgb(0xE1, 0x57, 0x59)), 1.5) { DashStyle = DashStyles.Dash };
    static readonly Typeface Face = new("Segoe UI");

    public TimelineChart()
    {
        ClipToBounds = true;
        MouseMove += (_, e) => { _hoverX = e.GetPosition(this).X; InvalidateVisual(); };
        MouseLeave += (_, _) => { _hoverX = null; InvalidateVisual(); };
    }

    public void SetData(IReadOnlyList<ChartSeries> series, int seconds, IReadOnlyList<DeathMark> deaths, int smoothing)
    {
        _series = series;
        _seconds = Math.Max(1, seconds);
        _deaths = deaths;
        _smoothed = series.Select(s => Smooth(s.PerSecond, Math.Max(1, smoothing))).ToArray();
        InvalidateVisual();
    }

    /// <summary>Centered moving average: damage per second around each point.</summary>
    static double[] Smooth(long[] v, int w)
    {
        var r = new double[v.Length];
        int half = w / 2;
        for (int i = 0; i < v.Length; i++)
        {
            int a = Math.Max(0, i - half), b = Math.Min(v.Length - 1, i - half + w - 1);
            long sum = 0;
            for (int j = a; j <= b; j++) sum += v[j];
            r[i] = (double)sum / (b - a + 1);
        }
        return r;
    }

    FormattedText Label(string s, double size = 11, Brush? brush = null) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, brush ?? Text, 1.0);

    static double NiceStep(double range, int target)
    {
        double raw = range / target, mag = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(raw, 1e-9))));
        double n = raw / mag;
        return (n < 1.5 ? 1 : n < 3 ? 2 : n < 7 ? 5 : 10) * mag;
    }

    static string Time(int s) => $"{s / 60}:{s % 60:00}";

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));   // solid, and lets the whole area get mouse events
        var plot = new Rect(Left, Top, Math.Max(10, w - Left - Right), Math.Max(10, h - Top - Bottom));
        if (_series.Count == 0)
        {
            dc.DrawText(Label("No damage in this fight yet.", 13), new Point(plot.Left + 10, plot.Top + 10));
            return;
        }

        double maxY = Math.Max(1, _smoothed.Max(s => s.Length == 0 ? 0 : s.Max())) * 1.1;
        double X(double sec) => plot.Left + plot.Width * (_seconds <= 1 ? 0.5 : sec / (_seconds - 1));
        double Y(double v) => plot.Bottom - plot.Height * v / maxY;

        // Grid and axes.
        double yStep = NiceStep(maxY, 5);
        for (double v = 0; v <= maxY; v += yStep)
        {
            dc.DrawLine(GridPen, new Point(plot.Left, Y(v)), new Point(plot.Right, Y(v)));
            var t = Label(v.ToString("N0"));
            dc.DrawText(t, new Point(plot.Left - t.Width - 8, Y(v) - t.Height / 2));
        }
        double xStep = Math.Max(1, NiceStep(_seconds, 8));
        for (double s = 0; s < _seconds; s += xStep)
        {
            var t = Label(Time((int)s));
            dc.DrawText(t, new Point(X(s) - t.Width / 2, plot.Bottom + 6));
        }
        dc.DrawLine(AxisPen, plot.BottomLeft, plot.BottomRight);

        // Deaths.
        foreach (var d in _deaths)
        {
            double x = X(d.Second);
            dc.DrawLine(d.Friendly ? DeathPen : KillPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }

        // Lines.
        for (int i = 0; i < _series.Count; i++)
        {
            var pts = _smoothed[i];
            if (pts.Length == 0) continue;
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(X(0), Y(pts[0])), false, false);
                for (int s = 1; s < pts.Length; s++) g.LineTo(new Point(X(s), Y(pts[s])), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(_series[i].Color), 2) { LineJoin = PenLineJoin.Round }, geo);
        }

        // Legend: name and average DPS over the whole fight.
        double ly = plot.Top;
        for (int i = 0; i < _series.Count; i++)
        {
            var s = _series[i];
            dc.DrawRectangle(new SolidColorBrush(s.Color), null, new Rect(plot.Right + 14, ly + 4, 10, 10));
            dc.DrawText(Label($"{s.Name}  {s.PerSecond.Sum() / (double)_seconds:N0}"), new Point(plot.Right + 30, ly));
            ly += 18;
        }

        // Hover: values at that second, highest first.
        if (_hoverX is double hx && hx >= plot.Left && hx <= plot.Right)
        {
            int sec = (int)Math.Round((hx - plot.Left) / plot.Width * Math.Max(1, _seconds - 1));
            sec = Math.Clamp(sec, 0, _seconds - 1);
            double x = X(sec);
            dc.DrawLine(HoverPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            var lines = new List<(string, Brush)> { ($"{Time(sec)}", Text) };
            lines.AddRange(_series.Select((s, i) => (s, v: _smoothed[i].Length > sec ? _smoothed[i][sec] : 0))
                .Where(p => p.v > 0).OrderByDescending(p => p.v)
                .Select(p => ($"{p.s.Name}: {p.v:N0}", (Brush)new SolidColorBrush(p.s.Color))));
            lines.AddRange(_deaths.Where(d => Math.Abs(d.Second - sec) <= 1)
                .Select(d => ($"✕ {d.Name}" + (d.KilledBy.Length > 0 ? $" ({d.KilledBy})" : ""), Text)));
            var texts = lines.Select(l => Label(l.Item1, 12, l.Item2)).ToList();
            double bw = texts.Max(t => t.Width) + 16, bh = texts.Sum(t => t.Height) + 10;
            double bx = x + 12 + bw > plot.Right ? x - 12 - bw : x + 12;
            dc.DrawRoundedRectangle(Tip, AxisPen, new Rect(bx, plot.Top + 6, bw, bh), 4, 4);
            double ty = plot.Top + 11;
            foreach (var t in texts) { dc.DrawText(t, new Point(bx + 8, ty)); ty += t.Height; }
        }
    }
}
