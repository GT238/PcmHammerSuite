using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// The hex view: the open BIN's bytes, offset, hex and ASCII, sixteen a row, with a jump to any table and a direct
/// byte editor. Edits write into the BIN in memory (the Tune page shows the change in any open table, and Save As
/// puts the file on disk with corrected checksums). They are deliberately simple: write and undo-last, here — the
/// table grid is where values get their meaning from the XDF.
/// </summary>
public partial class HexWindow : Window
{
    private readonly TuneViewModel viewModel;
    private readonly Action? binEdited;
    private readonly List<(string Name, int Start, int End)> tables = new();
    private readonly List<(int Offset, byte[] Before)> undos = new();

    public HexWindow(TuneViewModel viewModel, Action? binEdited = null)
    {
        this.viewModel = viewModel;
        this.binEdited = binEdited;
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

        // The tables of the loaded XDF (wherever they sit in the tree), for the jump list and the row shading.
        this.tables.Clear();
        this.Walk(this.viewModel.Categories);

        dump.Items.Clear();
        for (int offset = 0; offset < bin.Length; offset += 16)
        {
            dump.Items.Add(this.RowFor(bin, offset));
        }

        tableList.Items.Clear();
        foreach ((string name, int start, int end) in this.tables)
        {
            tableList.Items.Add($"{name}  (0x{start:X}-0x{end:X})");
        }

        note.Text = bin.Length.ToString("N0") + " bytes.";
    }

    private ListBoxItem RowFor(byte[] bin, int offset)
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

        // Rows inside the table open in the editor are shaded, so the bytes with meaning stand out.
        ListBoxItem item = new() { Content = line.ToString(), Tag = offset };
        if (this.viewModel.Editor != null)
        {
            (int start, int end) = TuneViewModel.Extent(this.viewModel.Editor.Table);
            if (offset + count > start && offset <= end)
            {
                item.Background = new SolidColorBrush(Color.FromRgb(0x1D, 0x30, 0x3E));
            }
        }

        return item;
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

    private void OnRowSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (this.FindControl<ListBox>("Dump")!.SelectedItem is ListBoxItem { Tag: int offset })
        {
            string? table = this.viewModel.TableNameAt(offset);
            this.FindControl<TextBlock>("RowInfo")!.Text = table == null
                ? "0x" + offset.ToString("X") + " — not inside a table of this definition."
                : "0x" + offset.ToString("X") + " — inside \"" + table + "\".";
        }
    }

    /// <summary>Write hex pairs at a hex offset, straight into the open BIN's bytes.</summary>
    internal void WriteBytes(string? offsetText, string? bytesText)
    {
        byte[]? bin = this.viewModel.BinData;
        if (bin == null)
        {
            return;
        }

        if (!HexTools.TryParseAddress(offsetText, out int offset) || offset < 0 || offset >= bin.Length)
        {
            this.FindControl<TextBlock>("EditsInfo")!.Text = "The offset must be a hex number inside the BIN, such as 0x8360.";
            return;
        }

        if (!HexTools.TryParsePattern(bytesText, out byte[] bytes) || bytes.Length == 0)
        {
            this.FindControl<TextBlock>("EditsInfo")!.Text = "The bytes are hex pairs separated by spaces, such as 4A FC.";
            return;
        }

        if (offset + bytes.Length > bin.Length)
        {
            this.FindControl<TextBlock>("EditsInfo")!.Text = "That write would run past the end of the BIN.";
            return;
        }

        byte[] before = bin.AsSpan(offset, bytes.Length).ToArray();
        bytes.CopyTo(bin, offset);
        this.undos.Add((offset, before));
        this.FindControl<Button>("UndoB")!.IsEnabled = true;
        this.RefreshLines(offset, offset + bytes.Length - 1);
        this.binEdited?.Invoke();

        this.FindControl<TextBlock>("EditsInfo")!.Text =
            $"Wrote {bytes.Length} byte(s) at 0x{offset:X} (not saved yet).";
    }

    private void OnWrite(object? sender, RoutedEventArgs e) =>
        this.WriteBytes(this.FindControl<TextBox>("OffsetBox")!.Text, this.FindControl<TextBox>("BytesBox")!.Text);

    /// <summary>Take the last write back.</summary>
    internal bool UndoLast()
    {
        if (this.undos.Count == 0 || this.viewModel.BinData == null)
        {
            return false;
        }

        (int offset, byte[] before) = this.undos[^1];
        this.undos.RemoveAt(this.undos.Count - 1);
        before.CopyTo(this.viewModel.BinData, offset);
        this.FindControl<Button>("UndoB")!.IsEnabled = this.undos.Count > 0;
        this.RefreshLines(offset, offset + before.Length - 1);
        this.binEdited?.Invoke();
        this.FindControl<TextBlock>("EditsInfo")!.Text = "Took back the write at 0x" + offset.ToString("X") + ".";
        return true;
    }

    private void OnUndo(object? sender, RoutedEventArgs e) => this.UndoLast();

    /// <summary>Rebuild the dump rows the byte range touches, so the change shows at once.</summary>
    private void RefreshLines(int from, int to)
    {
        ListBox dump = this.FindControl<ListBox>("Dump")!;
        if (this.viewModel.BinData is not { } bin)
        {
            return;
        }

        int first = Math.Max(0, from / 16);
        int last = Math.Min((bin.Length - 1) / 16, to / 16);
        for (int row = first; row <= last; row++)
        {
            if (row < dump.Items.Count && dump.Items[row] is ListBoxItem item)
            {
                ListBoxItem fresh = this.RowFor(bin, row * 16);
                item.Content = fresh.Content;
                item.Background = fresh.Background;
            }
        }
    }
}
