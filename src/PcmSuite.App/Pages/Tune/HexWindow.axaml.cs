using System.Globalization;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// A read-only look at the open BIN's bytes: offset, hex and ASCII, sixteen bytes a row, with a jump to any table's
/// first byte. The table editing stays in the grid, where the XDF gives values their meaning.
/// </summary>
public partial class HexWindow : Window
{
    private readonly TuneViewModel viewModel;
    private readonly List<(string Name, int Start, int End)> tables = new();

    public HexWindow(TuneViewModel viewModel)
    {
        this.viewModel = viewModel;
        AvaloniaXamlLoader.Load(this);
        this.Fill();
    }

    private void Fill()
    {
        ComboBox tableList = this.FindControl<ComboBox>("TableList")!;
        TextBlock note = this.FindControl<TextBlock>("Note")!;
        ListBox dump = this.FindControl<ListBox>("Dump")!;

        if (this.viewModel.BinData is not { } bin)
        {
            note.Text = "Open a BIN first.";
            return;
        }

        // The tables of the loaded XDF (wherever they sit in the tree), for the jump list.
        this.tables.Clear();
        this.Walk(this.viewModel.Categories);

        dump.Items.Clear();
        for (int offset = 0; offset < bin.Length; offset += 16)
        {
            int count = Math.Min(16, bin.Length - offset);
            System.Text.StringBuilder line = new(80);
            line.Append("0x").Append(offset.ToString("X6", CultureInfo.InvariantCulture)).Append("  ");
            for (int i = 0; i < 16; i++)
            {
                line.Append(i < count ? bin[offset + i].ToString("X2", CultureInfo.InvariantCulture) : "  ").Append(' ');
                if (i == 7)
                {
                    line.Append(' ');
                }
            }

            line.Append(' ');
            for (int i = 0; i < count; i++)
            {
                byte b = bin[offset + i];
                line.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
            }

            dump.Items.Add(line.ToString());
        }

        tableList.Items.Clear();
        foreach ((string name, int start, int end) in this.tables)
        {
            tableList.Items.Add($"{name}  (0x{start:X}-0x{end:X})");
        }

        note.Text = bin.Length.ToString("N0") + " bytes, read only.";
    }

    private void Walk(System.Collections.ObjectModel.ObservableCollection<ParameterNode> nodes)
    {
        foreach (ParameterNode node in nodes)
        {
            if (node.Table != null)
            {
                (int start, int end) = TuneViewModel.Extent(node.Table);
                this.tables.Add((node.Table.Name, start, end));
            }

            this.Walk(node.Children);
        }
    }

    private void OnGo(object? sender, RoutedEventArgs e)
    {
        ListBox dump = this.FindControl<ListBox>("Dump")!;
        if (this.FindControl<ComboBox>("TableList")!.SelectedIndex is { } index && index >= 0 && index < this.tables.Count)
        {
            int line = this.tables[index].Start / 16;
            if (line >= 0 && line < dump.Items.Count)
            {
                dump.SelectedIndex = line;
                dump.ScrollIntoView(dump.SelectedItem);
            }
        }
    }
}
