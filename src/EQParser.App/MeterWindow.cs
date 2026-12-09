using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EQParser.Core;

namespace EQParser.App;

/// <summary>Small always-on-top DPS meter for the newest fight, to keep beside the game.</summary>
public sealed class MeterWindow : Window
{
    readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 6, 8, 2), TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _sub = new() { Opacity = 0.7, Margin = new Thickness(8, 0, 8, 4), FontSize = 11 };
    readonly StackPanel _bars = new() { Margin = new Thickness(6, 0, 6, 6) };

    public MeterWindow()
    {
        Title = "DPS meter";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.ToolWindow;
        var root = new StackPanel();
        root.Children.Add(_title);
        root.Children.Add(_sub);
        root.Children.Add(_bars);
        Content = root;
    }

    public void Show(EncounterReport r, Func<string, Color> colorOf)
    {
        _title.Text = r.Title;
        _sub.Text = $"{r.Seconds}s   ·   {r.TotalDamage / (double)r.Seconds:N0} DPS   ·   {r.TotalDamage:N0}";
        _bars.Children.Clear();
        double max = r.Damage.Count == 0 ? 1 : Math.Max(1, r.Damage.Max(a => a.Total));
        foreach (var a in r.Damage)
        {
            var g = new Grid { Height = 22, Margin = new Thickness(0, 1, 0, 1) };
            g.Children.Add(new Border
            {
                Background = new SolidColorBrush(colorOf(a.Name)) { Opacity = 0.6 }, CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2, 356 * a.Total / max),
            });
            var row = new DockPanel { Margin = new Thickness(6, 0, 6, 0) };
            // Rolling figure: the last six seconds of the fight, beside the whole-fight average.
            long recent = r.Timeline.TryGetValue(a.Name, out var line) ? line.Skip(Math.Max(0, line.Length - 6)).Sum() : 0;
            var right = new TextBlock { Text = $"{recent / 6.0:N0} now   ·   {a.PerSecond:N0}  ({a.Pct:F0}%)", VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            row.Children.Add(new TextBlock { Text = a.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            g.Children.Add(row);
            _bars.Children.Add(g);
        }
    }
}
