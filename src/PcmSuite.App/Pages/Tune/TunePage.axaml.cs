using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// The Tune page's view, section A (view, save). The BIN and its XDF are chosen on the Vehicle page, with the project;
/// this page shows what the Tuner's <see cref="TuneViewModel"/> loaded (MainWindow creates it once for the whole app)
/// and adds what the app's style needs: the saved-BIN name, and the table drawn as a read-only grid - headings, values
/// coloured by their size, and cells that differ from the comparison BIN in orange. Editing is the next section.
/// </summary>
public partial class TunePage : UserControl
{
    private TuneViewModel? viewModel;
    private ValueEditorViewModel? hookedEditor;
    private TextBox[,] cells = new TextBox[0, 0];

    public TunePage()
    {
        this.InitializeComponent();
        this.DataContextChanged += (_, _) => this.Wire();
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

        // Detached in OnUnloaded: the page is rebuilt on every navigation, the view model is not.
        viewModel.PropertyChanged += this.OnViewModelChanged;
        this.RefreshSaveName();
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

    /// <summary>The suggested name for the next saved tune (the project's edits folder gets it on Save As).</summary>
    private void RefreshSaveName()
    {
        this.SaveNameBox.Text = this.viewModel?.CurrentProject == null
            ? string.Empty
            : this.viewModel.SuggestedSaveName();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            // A table opened, closed or switched: rebuild the grid. A BIN opened (on the Vehicle page) or saved: the
            // suggested name changes with it, and whatever table is open shows the new BIN's values.
            case nameof(TuneViewModel.ActiveTab):
            case nameof(TuneViewModel.Editor):
            case nameof(TuneViewModel.BinName):
            case nameof(TuneViewModel.CurrentProject):
                this.RefreshSaveName();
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
