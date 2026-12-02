using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// The Tune page's view, section A (open, view, save). The decisions are in the Tuner's <see cref="TuneViewModel"/>,
/// which MainWindow creates once for the whole app; the page adds what the app's style needs around it - the project's
/// BIN list, the XDF list, the saved-BIN name - and draws the selected table as a read-only grid (cells are coloured by
/// their value, and cells that differ from the comparison BIN show orange). Editing is the next section.
/// </summary>
public partial class TunePage : UserControl
{
    private TuneViewModel? viewModel;
    private ValueEditorViewModel? hookedEditor;
    private TextBox[,] cells = new TextBox[0, 0];
    private readonly ObservableCollection<BinChoice> bins = new();
    private readonly ObservableCollection<XdfChoice> xdfs = new();

    public TunePage()
    {
        this.InitializeComponent();
        this.DataContextChanged += (_, _) => this.Wire();
    }

    /// <summary>A BIN in the open project (a saved tune or a read), for the picker.</summary>
    private sealed record BinChoice(string Path, string Folder)
    {
        public override string ToString() => System.IO.Path.GetFileName(this.Path) + "  (" + this.Folder + ")";
    }

    /// <summary>An XDF in the project folder or the shared library, for the picker.</summary>
    private sealed record XdfChoice(string Path)
    {
        public override string ToString() => System.IO.Path.GetFileName(this.Path);
    }

    private void Wire()
    {
        if (this.DataContext is not TuneViewModel viewModel)
        {
            return;
        }

        if (this.viewModel != null && this.viewModel != viewModel)
        {
            this.viewModel.PropertyChanged -= this.OnViewModelChanged;
        }

        this.viewModel = viewModel;
        this.BinList.ItemsSource = this.bins;
        this.XdfList.ItemsSource = this.xdfs;

        // Detached in OnUnloaded: the page is rebuilt on every navigation, the view model is not.
        viewModel.PropertyChanged += this.OnViewModelChanged;
        this.RefreshLists();
        this.BuildEditor();
    }

    protected override void OnUnloaded(Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (this.viewModel != null)
        {
            this.viewModel.PropertyChanged -= this.OnViewModelChanged;
        }

        this.UnhookEditor();
        this.viewModel = null;
        base.OnUnloaded(e);
    }

    /// <summary>The project's BINs and XDFs, and the suggested name for the next saved tune.</summary>
    private void RefreshLists()
    {
        this.bins.Clear();
        this.xdfs.Clear();
        this.SaveNameBox.Text = string.Empty;
        if (this.viewModel?.CurrentProject is not { } project)
        {
            return;
        }

        List<BinChoice> found = new();
        foreach ((string folder, string label) in new[] { (project.EditsFolder, "edits"), (project.ReadsFolder, "reads"), (project.ProjectFolder, "project") })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (string file in Directory.GetFiles(folder, "*.bin"))
            {
                found.Add(new BinChoice(file, label));
            }
        }

        foreach (BinChoice choice in found.OrderByDescending(f => File.GetLastWriteTime(f.Path)))
        {
            this.bins.Add(choice);
        }

        foreach (string folder in new[] { project.ProjectFolder, ProjectInfo.XdfLibraryFolder })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (string file in Directory.GetFiles(folder, "*.xdf").OrderBy(f => System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            {
                XdfChoice choice = new XdfChoice(file);
                if (!this.xdfs.Contains(choice))
                {
                    this.xdfs.Add(choice);
                }
            }
        }

        this.SaveNameBox.Text = this.viewModel.SuggestedSaveName();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            // A table opened, closed or switched: rebuild the grid. A BIN opened or saved: the lists change with it
            // (and whatever table is open shows the new BIN's values).
            case nameof(TuneViewModel.ActiveTab):
            case nameof(TuneViewModel.Editor):
            case nameof(TuneViewModel.BinName):
            case nameof(TuneViewModel.CurrentProject):
                this.RefreshLists();
                this.BuildEditor();
                break;

            // A comparison arrived (for example against the project's base BIN): re-style the cells that are now known
            // to differ.
            case nameof(TuneViewModel.IsComparing):
            case nameof(TuneViewModel.ReferenceName):
                this.RefreshCellTexts();
                break;
        }
    }

    /// <summary>The selected table as a read-only grid: headings, values coloured by their size, changes in orange.</summary>
    private void BuildEditor()
    {
        this.UnhookEditor();
        this.GridHost.Content = null;
        this.cells = new TextBox[0, 0];

        ValueEditorViewModel? editor = this.viewModel?.Editor;
        if (editor == null)
        {
            return;
        }

        this.hookedEditor = editor;
        editor.DataChanged += this.OnEditorDataChanged;

        // A flag is one switch; it opens for editing in the next section, so it is shown set but disabled here.
        if (editor.IsFlag)
        {
            CheckBox box = new() { Content = "Enabled", IsChecked = editor.GetFlag(), IsEnabled = false };
            this.GridHost.Content = box;
            return;
        }

        Grid grid = new();
        int rowOffset = editor.HasColumnLabels ? 1 : 0;
        int colOffset = editor.HasRowLabels ? 1 : 0;
        bool hasNotes = Enumerable.Range(0, editor.Rows).Any(r => DtcCatalog.Describe(editor.RowLabel(r)) != null);
        for (int i = 0; i < rowOffset + editor.Rows; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }

        for (int i = 0; i < colOffset + editor.Columns + (hasNotes ? 1 : 0); i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        }

        if (editor.HasColumnLabels)
        {
            for (int c = 0; c < editor.Columns; c++)
            {
                grid.Children.Add(Header(editor.ColumnLabel(c), 0, colOffset + c));
            }
        }

        (double min, double max) = editor.Range();
        this.cells = new TextBox[editor.Rows, editor.Columns];
        for (int r = 0; r < editor.Rows; r++)
        {
            if (editor.HasRowLabels)
            {
                grid.Children.Add(Header(editor.RowLabel(r), rowOffset + r, 0));
            }

            for (int c = 0; c < editor.Columns; c++)
            {
                TextBox box = new()
                {
                    Text = editor.CellText(r, c),
                    MinWidth = 56,
                    TextAlignment = TextAlignment.Center,
                    Padding = new Thickness(2, 2),
                    MinHeight = 28,   // the theme's default (32) is what made the rows 34 px apart
                    Margin = new Thickness(1),
                    FontFamily = new FontFamily("Consolas, Menlo, DejaVu Sans Mono, monospace"),
                    IsReadOnly = true,   // this section reads; typing arrives with editing
                };
                box.SetValue(Grid.RowProperty, rowOffset + r);
                box.SetValue(Grid.ColumnProperty, colOffset + c);
                this.StyleCell(box, editor, r, c, min, max);
                grid.Children.Add(box);
                this.cells[r, c] = box;
            }

            // A trouble-code row gets its meaning beside the cell.
            if (DtcCatalog.Describe(editor.RowLabel(r)) is { } meaning)
            {
                TextBlock note = new()
                {
                    Text = meaning,
                    Opacity = 0.7,
                    FontSize = 12,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 0, 0),
                };
                note.SetValue(Grid.RowProperty, rowOffset + r);
                note.SetValue(Grid.ColumnProperty, colOffset + editor.Columns);
                grid.Children.Add(note);
            }
        }

        this.GridHost.Content = grid;
    }

    private void OnEditorDataChanged() => this.RefreshCellTexts();

    /// <summary>New values (or a new comparison): update the cells' text and styling in place.</summary>
    private void RefreshCellTexts()
    {
        ValueEditorViewModel? editor = this.hookedEditor;
        if (editor == null || this.cells.GetLength(0) != editor.Rows || this.cells.GetLength(1) != editor.Columns)
        {
            return;
        }

        (double min, double max) = editor.Range();
        for (int r = 0; r < editor.Rows; r++)
        {
            for (int c = 0; c < editor.Columns; c++)
            {
                this.cells[r, c].Text = editor.CellText(r, c);
                this.StyleCell(this.cells[r, c], editor, r, c, min, max);
            }
        }
    }

    private void StyleCell(TextBox box, ValueEditorViewModel editor, int row, int column, double min, double max)
    {
        if (editor.IsChanged(row, column))
        {
            // Differs from the comparison BIN (often the project's base): orange, so an edit is never mistaken for stock.
            box.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x34, 0x13));
            box.Foreground = new SolidColorBrush(Color.Parse("#E8A838"));
            return;
        }

        // A quiet heat scale: darker for small values, brighter for large ones, so a table reads as a shape.
        double span = max - min;
        double t = span < 1e-9 ? 0.5 : (editor.Scaled(row, column) - min) / span;
        box.Background = new SolidColorBrush(Color.FromRgb(
            (byte)(0x20 + t * 0x10),
            (byte)(0x26 + t * 0x3E),
            (byte)(0x2E + t * 0x58)));
        box.Foreground = new SolidColorBrush(Color.FromRgb(0xD0, 0xD8, 0xE0));
    }

    private void UnhookEditor()
    {
        if (this.hookedEditor != null)
        {
            this.hookedEditor.DataChanged -= this.OnEditorDataChanged;
        }

        this.hookedEditor = null;
    }

    private static TextBlock Header(string text, int row, int column)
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

    // ── The page's own actions ────────────────────────────────────

    private void OnOpenBin(object? sender, RoutedEventArgs e)
    {
        if (this.BinList.SelectedItem is BinChoice choice)
        {
            _ = this.viewModel?.OpenBinAsync(choice.Path);
        }
        else if (this.viewModel != null)
        {
            this.viewModel.Status = "Pick a BIN from the list first (the open project's saved tunes and reads).";
        }
    }

    private void OnAutoXdf(object? sender, RoutedEventArgs e) => _ = this.viewModel?.AutoDetectXdfAsync();

    private void OnUseXdf(object? sender, RoutedEventArgs e)
    {
        if (this.XdfList.SelectedItem is XdfChoice choice)
        {
            _ = this.viewModel?.OpenXdfAsync(choice.Path);
        }
        else if (this.viewModel != null)
        {
            this.viewModel.Status = "Pick an XDF from the list first (the project folder and the shared library).";
        }
    }

    private void OnSaveAs(object? sender, RoutedEventArgs e)
    {
        TuneViewModel? viewModel = this.viewModel;
        if (viewModel == null)
        {
            return;
        }

        string name = this.SaveNameBox.Text?.Trim() ?? string.Empty;
        if (viewModel.SaveFolder is not { } folder)
        {
            viewModel.Status = "Open a project on the Vehicle page first: the saved BIN goes to its edits folder.";
            return;
        }

        if (name.Length == 0)
        {
            viewModel.Status = "Give the saved BIN a name (one is suggested from the open BIN).";
            return;
        }

        _ = viewModel.SaveAsAsync(System.IO.Path.Combine(folder, name));
    }

    private void OnCheckChecksums(object? sender, RoutedEventArgs e) => _ = this.viewModel?.CheckChecksumsAsync();

    private void OnSendToReadWrite(object? sender, RoutedEventArgs e) => this.viewModel?.RequestSendToFlash();

    private void OnCloseTab(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is EditorTab tab)
        {
            this.viewModel?.CloseTab(tab);
        }
    }
}
