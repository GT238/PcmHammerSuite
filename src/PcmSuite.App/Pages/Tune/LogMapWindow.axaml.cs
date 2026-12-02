using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using Avalonia.Media;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// The log map: a recorded log (from the project's logs folder) laid over the open table. Each cell shows the chosen
/// statistic (average, maximum, hits) of the log rows that fell into it, and its colour shows how full the cell ran.
/// This is what turns a drive into "these cells never happen, these need work".
/// </summary>
public partial class LogMapWindow : Window
{
    private readonly LogMapViewModel map;

    public LogMapWindow(LogMapViewModel map, IReadOnlyList<string> logFiles)
    {
        this.map = map;
        AvaloniaXamlLoader.Load(this);

        ComboBox files = this.FindControl<ComboBox>("LogFileList")!;
        foreach (string file in logFiles)
        {
            files.Items.Add(new LogFileChoice(file));
        }

        files.SelectedIndex = logFiles.Count - 1;    // newest first: start on the latest

        ComboBox stat = this.FindControl<ComboBox>("StatBox")!;
        foreach (CellStat choice in Enum.GetValues<CellStat>())
        {
            stat.Items.Add(choice);
        }

        stat.SelectedItem = CellStat.Average;
        this.FindControl<TextBlock>("Summary")!.Text = this.map.TableName + " — " + this.map.Status;
    }

    private sealed record LogFileChoice(string Path)
    {
        public override string ToString() => System.IO.Path.GetFileName(this.Path);
    }

    private async void OnLoad(object? sender, RoutedEventArgs e)
    {
        if (this.FindControl<ComboBox>("LogFileList")!.SelectedItem is LogFileChoice choice)
        {
            bool loaded = await this.map.LoadAsync(choice.Path);
            this.FindControl<TextBlock>("LoadStatus")!.Text = loaded ? this.map.LogName : this.map.Status;
            if (loaded)
            {
                this.FillColumnPickers();
            }
        }
    }

    /// <summary>Fill the column pickers; the engine has already guessed engine speed and load from the headings.</summary>
    private void FillColumnPickers()
    {
        ComboBox rpm = this.FindControl<ComboBox>("RpmBox")!;
        ComboBox load = this.FindControl<ComboBox>("LoadBox")!;
        ComboBox value = this.FindControl<ComboBox>("ValueBox")!;
        foreach (string heading in this.map.Headings)
        {
            rpm.Items.Add(heading);
            load.Items.Add(heading);
            value.Items.Add(heading);
        }

        rpm.SelectedIndex = this.map.RpmIndex;
        load.SelectedIndex = this.map.LoadIndex;
        value.SelectedIndex = this.map.ValueIndex;
    }

    private void OnStatChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (this.FindControl<ComboBox>("StatBox")!.SelectedItem is CellStat stat)
        {
            this.map.Stat = stat;
        }
    }

    private void OnCalculate(object? sender, RoutedEventArgs e)
    {
        this.map.RpmIndex = this.FindControl<ComboBox>("RpmBox")!.SelectedIndex;
        this.map.LoadIndex = this.FindControl<ComboBox>("LoadBox")!.SelectedIndex;
        this.map.ValueIndex = this.FindControl<ComboBox>("ValueBox")!.SelectedIndex;
        this.map.RpmOnColumns = this.FindControl<CheckBox>("RpmOnColumnsBox")!.IsChecked == true;

        if (!this.map.Calculate())
        {
            this.FindControl<TextBlock>("Summary")!.Text = this.map.Status;
            return;
        }

        this.FindControl<TextBlock>("Summary")!.Text = this.map.Summary + " — " + this.map.TableName;
        this.BuildGrid();
    }

    /// <summary>The table as a heat map of the log: brighter where the engine spent its time (or ran its hardest).</summary>
    private void BuildGrid()
    {
        Grid grid = new();
        int rows = this.map.Stats?.Rows ?? 0;
        int columns = this.map.Stats?.Columns ?? 0;
        if (rows == 0 || columns == 0)
        {
            return;
        }

        bool rpmAcross = this.map.RpmOnColumns;
        string xAxis = rpmAcross ? "RPM" : "Load";
        string yAxis = rpmAcross ? "Load" : "RPM";

        for (int i = 0; i < 1 + rows; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }

        for (int i = 0; i < 1 + columns; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        }

        for (int c = 0; c < columns; c++)
        {
            grid.Children.Add(this.Header(xAxis + " " + this.map.ColumnAxis[c], 0, 1 + c));
        }

        double brightest = Math.Max(1, this.map.Stats!.Used);
        double maxFraction = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                maxFraction = Math.Max(maxFraction, this.map.Fraction(r, c));
            }
        }

        for (int r = 0; r < rows; r++)
        {
            grid.Children.Add(this.Header(yAxis + " " + this.map.RowAxis[r], 1 + r, 0));
            for (int c = 0; c < columns; c++)
            {
                TextBlock cell = new()
                {
                    Text = this.map.CellText(r, c),
                    MinWidth = 52,
                    TextAlignment = TextAlignment.Center,
                    Padding = new Thickness(2, 2),
                    MinHeight = 26,
                    Margin = new Thickness(1),
                    FontFamily = new FontFamily("Consolas, Menlo, DejaVu Sans Mono, monospace"),
                };
                cell.SetValue(Grid.RowProperty, 1 + r);
                cell.SetValue(Grid.ColumnProperty, 1 + c);

                double t = maxFraction < 1e-9 ? 0 : this.map.Fraction(r, c) / maxFraction;
                cell.Background = new SolidColorBrush(Color.FromRgb(
                    (byte)(0x20 + t * 0x60),
                    (byte)(0x26 + t * 0x50),
                    (byte)(0x2E + t * 0x10)));
                cell.Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0xE6, 0xEC));
                ToolTip.SetTip(cell, this.map.CellTip(r, c));
                grid.Children.Add(cell);
            }
        }

        this.FindControl<ContentControl>("GridHost")!.Content = grid;
    }

    private TextBlock Header(string text, int row, int column)
    {
        TextBlock header = new()
        {
            Text = text,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(4, 1),
            FontWeight = FontWeight.SemiBold,
            Opacity = 0.85,
        };
        header.SetValue(Grid.RowProperty, row);
        header.SetValue(Grid.ColumnProperty, column);
        return header;
    }
}
