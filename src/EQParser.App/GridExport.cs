using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;

namespace EQParser.App;

/// <summary>Right-click on any table: copy it, or save it as a CSV file for a spreadsheet.</summary>
static class GridExport
{
    public static void Attach(DataGrid grid, Action<string> notify)
    {
        var copy = new MenuItem { Header = "Copy table" };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(Text(grid, '\t')); notify("Table copied."); }
            catch (System.Runtime.InteropServices.COMException) { notify("Could not copy: the clipboard is in use by another program. Try again."); }
        };
        var save = new MenuItem { Header = "Save table as CSV..." };
        save.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = "eqparser.csv" };
            if (dlg.ShowDialog() != true) return;
            try { File.WriteAllText(dlg.FileName, Text(grid, ','), new UTF8Encoding(true)); notify("Saved " + dlg.FileName); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notify("Could not save: " + ex.Message); }
        };
        grid.ContextMenu = new ContextMenu { Items = { copy, save } };
    }

    /// <summary>The table as text, in the order and sorting shown. Numbers are plain (no thousands separators).</summary>
    public static string Text(DataGrid grid, char separator)
    {
        var columns = grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex)
            .Select(c => (Header: c.Header?.ToString() ?? "", Path: PathOf(c))).Where(c => c.Path != null).ToList();
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(separator, columns.Select(c => Quote(c.Header, separator))));
        foreach (var item in grid.Items)
            sb.AppendLine(string.Join(separator, columns.Select(c => Quote(Format(item.GetType().GetProperty(c.Path!)?.GetValue(item)), separator))));
        return sb.ToString();
    }

    static string? PathOf(DataGridColumn c) => c switch
    {
        DataGridBoundColumn { Binding: Binding b } => b.Path?.Path,
        DataGridComboBoxColumn { SelectedItemBinding: Binding b } => b.Path?.Path,
        _ => string.IsNullOrEmpty(c.SortMemberPath) ? null : c.SortMemberPath,
    };

    static string Format(object? v) => v switch
    {
        null => "",
        double d => Math.Round(d, 2).ToString(CultureInfo.InvariantCulture),
        DateTime t => t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    static string Quote(string s, char separator) =>
        s.Contains(separator) || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
