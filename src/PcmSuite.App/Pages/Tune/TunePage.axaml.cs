using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PcmSuite.App.Pages.ReadWrite;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// The Tune page's view. The BIN and its XDF are chosen on the Vehicle page, with the project; this page is the work
/// area. The decisions are the Tuner's <see cref="TuneViewModel"/> (created once for the whole app); the grid is this
/// page's own: click, drag or Shift+click selects a block, headings select a row or column, typing edits a cell,
/// Enter commits and moves down (Shift+Enter fills the block), Ctrl+C/V/Z/Y, +/- nudge. Cells are coloured by their
/// value, cells that differ from the comparison BIN in orange, and the "Live" toggle marks the cell the engine is in
/// right now, from the Log page's readings.
/// </summary>
public partial class TunePage : UserControl
{
    private TuneViewModel? viewModel;
    private ValueEditorViewModel? hookedEditor;
    private PatchViewModel? hookedPatch;
    private TextBox[,] cells = new TextBox[0, 0];

    /// <summary>For the tests: the grid's cells, row by row.</summary>
    internal TextBox[,] Cells => this.cells;
    private TextBox? editingBox;
    private bool dragging;
    private CellRange? shownSelection;
    private TextBox? liveCell;
    private LiveTraceViewModel? liveTrace;
    private DispatcherTimer? liveTimer;

    public TunePage()
    {
        this.InitializeComponent();
        this.GridHost.Focusable = true;
        this.GridHost.FocusAdorner = null;
        this.GridHost.KeyDown += this.OnGridKeyDown;
        this.GridHost.PointerReleased += this.OnGridPointerReleased;
        this.DataContextChanged += (_, _) => this.Wire();
    }

    /// <summary>One cell in the grid, for hit-testing and styling.</summary>
    private sealed record CellRef(int Row, int Column);

    /// <summary>The view model this page shows.</summary>
    public TuneViewModel ViewModel => (TuneViewModel)this.DataContext!;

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
        viewModel.PropertyChanged += this.OnViewModelChanged;
        this.RefreshSaveName();
        this.BuildEditor();
    }

    /// <summary>The page left the screen (another page chosen) or its window closed: stop listening to the engine and
    /// let its bindings go, or the engine's next change would touch controls that are no longer on screen — from the
    /// wrong thread, even.</summary>
    private void Detach()
    {
        this.StopLive();
        if (this.viewModel != null)
        {
            this.viewModel.PropertyChanged -= this.OnViewModelChanged;
        }

        this.UnhookEditor();
        this.viewModel = null;
        this.DataContext = null;    // deactivates every binding, including the closed window's own tree
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        this.Detach();
        base.OnUnloaded(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        // A closed window detaches its content without raising Unloaded.
        this.Detach();
        base.OnDetachedFromVisualTree(e);
    }

    // ── Following the view model ──────────────────────────────────

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TuneViewModel.ActiveTab):
            case nameof(TuneViewModel.Editor):
            case nameof(TuneViewModel.BinName):
            case nameof(TuneViewModel.CurrentProject):
                this.RefreshSaveName();
                this.BuildEditor();
                break;

            case nameof(TuneViewModel.Patch):
                this.HookPatch();
                break;

            case nameof(TuneViewModel.IsComparing):
            case nameof(TuneViewModel.ReferenceName):
                this.RefreshCellTexts();
                break;
        }
    }

    private void HookPatch()
    {
        if (this.hookedPatch != null)
        {
            this.hookedPatch.PropertyChanged -= this.OnPatchChanged;
        }

        this.hookedPatch = this.viewModel?.Patch;
        if (this.hookedPatch != null)
        {
            this.hookedPatch.PropertyChanged += this.OnPatchChanged;
        }
    }

    private void OnPatchChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PatchViewModel.State))
        {
            // The patch wrote (or took back) bytes: every open table shows the new values.
            this.RefreshCellTexts();
        }
    }

    private void RefreshSaveName()
    {
        this.SaveNameBox.Text = this.viewModel?.CurrentProject == null
            ? string.Empty
            : this.viewModel.SuggestedSaveName();
    }

    // ── The grid ──────────────────────────────────────────────────

    private void BuildEditor()
    {
        this.StopLive();
        this.UnhookEditor();
        this.EndEdit(false, 0);
        this.GridHost.Content = null;
        this.cells = new TextBox[0, 0];
        this.liveCell = null;
        this.SelectionText.Text = string.Empty;

        ValueEditorViewModel? editor = this.viewModel?.Editor;
        if (editor == null)
        {
            return;
        }

        this.hookedEditor = editor;
        editor.DataChanged += this.OnEditorDataChanged;
        editor.SelectionChanged += this.OnSelectionChanged;

        // A flag is one switch (its own undo step lives in the engine).
        if (editor.IsFlag)
        {
            CheckBox box = new() { Content = "Enabled", IsChecked = editor.GetFlag() };
            box.IsCheckedChanged += (_, _) => editor.SetFlag(box.IsChecked == true);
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
                TextBlock header = this.Header(editor.ColumnLabel(c), 0, colOffset + c);
                int column = c;
                header.PointerPressed += (_, _) =>
                {
                    this.EndEdit(false, 0);
                    editor.SelectColumn(column);
                    this.GridHost.Focus();
                };
                grid.Children.Add(header);
            }
        }

        this.cells = new TextBox[editor.Rows, editor.Columns];
        (double min, double max) = editor.Range();
        for (int r = 0; r < editor.Rows; r++)
        {
            if (editor.HasRowLabels)
            {
                TextBlock header = this.Header(editor.RowLabel(r), rowOffset + r, 0);
                int row = r;
                header.PointerPressed += (_, _) =>
                {
                    this.EndEdit(false, 0);
                    editor.SelectRow(row);
                    this.GridHost.Focus();
                };
                grid.Children.Add(header);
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
                    IsReadOnly = true,   // typing starts at a double click, Enter, F2 or a digit key
                };
                box.Tag = new CellRef(r, c);
                box.SetValue(Grid.RowProperty, rowOffset + r);
                box.SetValue(Grid.ColumnProperty, colOffset + c);
                box.PointerPressed += this.OnCellPressed;
                box.DoubleTapped += (_, _) => this.BeginEdit(r, c, null);
                this.StyleCell(box, editor, r, c, min, max);
                grid.Children.Add(box);
                this.cells[r, c] = box;

                // A trouble-code row gets its meaning beside the cell.
                if (c == editor.Columns - 1 && DtcCatalog.Describe(editor.RowLabel(r)) is { } meaning)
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
        }

        this.GridHost.Content = grid;
        this.GridHost.Focus();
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
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        header.SetValue(Grid.RowProperty, row);
        header.SetValue(Grid.ColumnProperty, column);
        return header;
    }

    private void UnhookEditor()
    {
        if (this.hookedEditor != null)
        {
            this.hookedEditor.DataChanged -= this.OnEditorDataChanged;
            this.hookedEditor.SelectionChanged -= this.OnSelectionChanged;
        }

        this.hookedEditor = null;
        this.shownSelection = null;
    }

    private void OnEditorDataChanged() => this.RefreshCellTexts();

    /// <summary>New values (an edit, undo, redo, a patch or a new comparison): update the cells in place.</summary>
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
                if (this.cells[r, c] != this.editingBox)
                {
                    this.cells[r, c].Text = editor.CellText(r, c);
                }

                this.StyleCell(this.cells[r, c], editor, r, c, min, max);
            }
        }

        this.SelectionText.Text = editor.SelectionStats();
    }

    /// <summary>The selection rectangle moved: restyle only the cells that entered or left it.</summary>
    private void OnSelectionChanged()
    {
        ValueEditorViewModel? editor = this.hookedEditor;
        if (editor == null || this.cells.GetLength(0) != editor.Rows || this.cells.GetLength(1) != editor.Columns)
        {
            return;
        }

        CellRange? before = this.shownSelection;
        CellRange? after = editor.Selection;
        this.shownSelection = after;
        int row0 = Math.Min(before?.Row0 ?? int.MaxValue, after?.Row0 ?? int.MaxValue);
        int col0 = Math.Min(before?.Col0 ?? int.MaxValue, after?.Col0 ?? int.MaxValue);
        int row1 = Math.Max(before?.Row1 ?? -1, after?.Row1 ?? -1);
        int col1 = Math.Max(before?.Col1 ?? -1, after?.Col1 ?? -1);
        (double min, double max) = editor.Range();
        for (int r = Math.Max(0, row0); r <= Math.Min(row1, editor.Rows - 1); r++)
        {
            for (int c = Math.Max(0, col0); c <= Math.Min(col1, editor.Columns - 1); c++)
            {
                this.StyleCell(this.cells[r, c], editor, r, c, min, max);
            }
        }

        this.SelectionText.Text = editor.SelectionStats();
    }

    private void StyleCell(TextBox box, ValueEditorViewModel editor, int row, int column, double min, double max)
    {
        bool selected = editor.Selection?.Contains(row, column) == true;

        if (editor.IsChanged(row, column))
        {
            // Differs from the comparison BIN (often the project's base): orange, so an edit is never mistaken for stock.
            box.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x34, 0x13));
            box.Foreground = new SolidColorBrush(Color.Parse("#E8A838"));
        }
        else
        {
            // A quiet heat scale: darker for small values, brighter for large ones, so a table reads as a shape.
            double span = max - min;
            double t = span < 1e-9 ? 0.5 : (editor.Scaled(row, column) - min) / span;
            box.Background = new SolidColorBrush(Color.FromRgb(
                (byte)(0x20 + t * 0x10),
                (byte)(0x26 + t * 0x3E),
                (byte)(0x2E + t * 0x58)));
            box.Foreground = new SolidColorBrush(Color.FromRgb(0xD0, 0xD8, 0xE0));
        }

        if (box == this.liveCell)
        {
            box.Background = new SolidColorBrush(Color.FromRgb(0x1D, 0x3E, 0x24));
            box.BorderBrush = new SolidColorBrush(Color.Parse("#4FC3F7"));
            box.BorderThickness = new Thickness(2);
            return;
        }

        box.BorderBrush = selected ? new SolidColorBrush(Color.Parse("#4FC3F7")) : Brushes.Transparent;
        box.BorderThickness = new Thickness(selected ? 2 : 1);

        if (editor.ReferenceText(row, column) is { } reference)
        {
            ToolTip.SetTip(box, editor.IsChanged(row, column) ? "Was: " + reference : null);
        }
        else
        {
            ToolTip.SetTip(box, null);
        }
    }

    // ── Selecting and editing ─────────────────────────────────────

    private void OnCellPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TextBox box || box.Tag is not CellRef cell || this.editingBox != null)
        {
            return;
        }

        PointerPointProperties props = e.GetCurrentPoint(box).Properties;
        if (!props.IsLeftButtonPressed)
        {
            return;
        }

        this.EndEdit(true, 0);
        bool extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        this.hookedEditor?.Select(cell.Row, cell.Column, extend);
        this.dragging = true;
        e.Pointer.Capture(this.GridHost);
        e.Handled = true;
    }

    /// <summary>A drag extends the selection; the pointer is captured on the grid, cells found by hit-testing.</summary>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!this.dragging || this.hookedEditor == null || this.editingBox != null)
        {
            return;
        }

        Point point = e.GetPosition(this.GridHost);
        if (this.GridHost.InputHitTest(point) is TextBox box && box.Tag is CellRef cell)
        {
            this.hookedEditor.Select(cell.Row, cell.Column, extend: true);
        }

        e.Handled = true;
    }

    private void OnGridPointerReleased(object? sender, PointerEventArgs e)
    {
        if (this.dragging)
        {
            this.dragging = false;
            this.GridHost.Focus();
            e.Handled = true;
        }
    }

    /// <summary>Grid-level keys: move the selection, start editing, nudge, and the clipboard and undo shortcuts.</summary>
    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        ValueEditorViewModel? editor = this.hookedEditor;
        if (editor == null)
        {
            return;
        }

        if (this.editingBox != null)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    string text = this.editingBox.Text ?? string.Empty;
                    if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                    {
                        editor.FillText(text);    // fill the whole block with the typed value
                    }

                    this.EndEdit(true, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0 : 1);
                    e.Handled = true;
                    break;

                case Key.Escape:
                    this.EndEdit(false, 0);
                    e.Handled = true;
                    break;

                case Key.Tab:
                    this.EndEdit(true, 0);
                    editor.Move(0, 1, false);
                    e.Handled = true;
                    break;
            }

            return;
        }

        bool extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Up: editor.Move(-1, 0, extend); e.Handled = true; break;
            case Key.Down: editor.Move(1, 0, extend); e.Handled = true; break;
            case Key.Left: editor.Move(0, -1, extend); e.Handled = true; break;
            case Key.Right: editor.Move(0, 1, extend); e.Handled = true; break;

            case Key.F2:
            case Key.Return:
                if (editor.Extent is { } cell)
                {
                    this.BeginEdit(cell.Row, cell.Column, null);
                    e.Handled = true;
                }

                break;

            case Key.Add or Key.OemPlus: editor.Nudge(1); e.Handled = true; break;
            case Key.Subtract or Key.OemMinus: editor.Nudge(-1); e.Handled = true; break;

            case Key.C when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                this.CopyToClipboard(editor.SelectionText());
                e.Handled = true;
                break;

            case Key.V when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                this.PasteFromClipboard();
                e.Handled = true;
                break;

            case Key.Z when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                this.viewModel?.UndoEdit();
                e.Handled = true;
                break;

            case Key.Y when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                this.viewModel?.RedoEdit();
                e.Handled = true;
                break;

            default:
                // A printable character starts an edit with it (spreadsheet style).
                if (e.KeySymbol is { Length: 1 } symbol && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
                {
                    if (editor.Extent is { } where)
                    {
                        this.BeginEdit(where.Row, where.Column, symbol);
                        e.Handled = true;
                    }
                }

                break;
        }
    }

    /// <summary>Put a cell into typing mode (double click, Enter, F2 or a digit key got here).</summary>
    private void BeginEdit(int row, int column, string? initial)
    {
        if (row >= this.cells.GetLength(0) || column >= this.cells.GetLength(1))
        {
            return;
        }

        this.EndEdit(true, 0);
        TextBox box = this.cells[row, column];
        this.editingBox = box;
        box.IsReadOnly = false;
        box.Focus();
        if (initial != null)
        {
            box.Text = initial;
            box.CaretIndex = initial.Length;
        }
        else
        {
            box.SelectAll();
        }
    }

    /// <summary>Finish typing into a cell. Commit stores the text; moveRows then steps the selection (Enter moves down).</summary>
    private void EndEdit(bool commit, int moveRows)
    {
        TextBox? box = this.editingBox;
        ValueEditorViewModel? editor = this.hookedEditor;
        if (box == null || editor == null || box.Tag is not CellRef cell)
        {
            this.editingBox = null;
            return;
        }

        this.editingBox = null;
        box.IsReadOnly = true;
        if (commit)
        {
            editor.TryCommit(cell.Row, cell.Column, box.Text ?? string.Empty, out _);
        }

        box.Text = editor.CellText(cell.Row, cell.Column);
        this.GridHost.Focus();
        if (moveRows != 0)
        {
            editor.Move(moveRows, 0, false);
        }
    }

    private async void CopyToClipboard(string? text)
    {
        if (text == null)
        {
            return;
        }

        if (TopLevel.GetTopLevel(this) is { } top)
        {
            await top.Clipboard.SetTextAsync(text);
        }
    }

    private async void PasteFromClipboard()
    {
        if (TopLevel.GetTopLevel(this) is { } top)
        {
            string? text = await top.Clipboard.TryGetTextAsync();
            if (text != null)
            {
                this.hookedEditor?.Paste(text);
            }
        }
    }

    // ── The live trace ────────────────────────────────────────────

    private void OnLiveOn(object? sender, RoutedEventArgs e)
    {
        ValueEditorViewModel? editor = this.hookedEditor;
        ILiveSource? source = this.viewModel?.LiveSource;
        if (editor == null || source == null)
        {
            return;
        }

        this.liveTrace = new LiveTraceViewModel(editor, source);
        this.liveTrace.PropertyChanged += this.OnLiveMoved;
        this.LiveStatus.Text = this.liveTrace.Status;
        this.liveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background,
            (_, _) =>
            {
                this.liveTrace?.Update();
                this.LiveStatus.Text = this.liveTrace?.Status;
            });
        this.liveTimer.Start();
    }

    private void OnLiveOff(object? sender, RoutedEventArgs e) => this.StopLive();

    private void StopLive()
    {
        this.liveTimer?.Stop();
        this.liveTimer = null;
        if (this.liveTrace != null)
        {
            this.liveTrace.PropertyChanged -= this.OnLiveMoved;
            this.liveTrace = null;
        }

        this.LiveStatus.Text = string.Empty;
        TextBox? was = this.liveCell;
        this.liveCell = null;
        if (was != null && was.Tag is CellRef cell && this.hookedEditor != null)
        {
            (double min, double max) = this.hookedEditor.Range();
            this.StyleCell(was, this.hookedEditor, cell.Row, cell.Column, min, max);
        }
    }

    private void OnLiveMoved(object? sender, PropertyChangedEventArgs e)
    {
        if (this.liveTrace == null || (e.PropertyName != nameof(LiveTraceViewModel.Row) && e.PropertyName != nameof(LiveTraceViewModel.Column)))
        {
            return;
        }

        TextBox? was = this.liveCell;
        this.liveCell = null;
        ValueEditorViewModel? editor = this.hookedEditor;
        if (editor == null)
        {
            return;
        }

        (double min, double max) = editor.Range();
        if (was != null && was.Tag is CellRef wasAt)
        {
            this.StyleCell(was, editor, wasAt.Row, wasAt.Column, min, max);
        }

        if (this.liveTrace.Row >= 0 && this.liveTrace.Column >= 0 &&
            this.liveTrace.Row < this.cells.GetLength(0) && this.liveTrace.Column < this.cells.GetLength(1))
        {
            TextBox now = this.cells[this.liveTrace.Row, this.liveTrace.Column];
            this.liveCell = now;
            this.StyleCell(now, editor, this.liveTrace.Row, this.liveTrace.Column, min, max);
        }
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

        _ = this.SaveAndKeepReportAsync(System.IO.Path.Combine(folder, name));
    }

    /// <summary>The page no longer shows the engine's Details block (a table's details are the hover tip on its name in
    /// the tree), so the full checksum report of a save or a check is kept as the status line's hover tip.</summary>
    private async Task SaveAndKeepReportAsync(string path)
    {
        if (this.viewModel == null)
        {
            return;
        }

        await this.viewModel.SaveAsAsync(path);
        this.KeepReport();
    }

    private async void OnCheckChecksums(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel == null)
        {
            return;
        }

        await this.viewModel.CheckChecksumsAsync();
        this.KeepReport();
    }

    /// <summary>Keep the report the engine just put in its Details, unless a table's details replaced it already.</summary>
    internal void KeepReport()
    {
        string? details = this.viewModel?.Details;
        ToolTip.SetTip(this.StatusText, !string.IsNullOrWhiteSpace(details) && !details.Contains("Address:")
            ? details + " (hover here after Save As or a checksum check to see this again)"
            : null);
    }

    private void OnSendToReadWrite(object? sender, RoutedEventArgs e) => this.viewModel?.RequestSendToFlash();

    private void OnUndo(object? sender, RoutedEventArgs e) => this.viewModel?.UndoEdit();

    private void OnRedo(object? sender, RoutedEventArgs e) => this.viewModel?.RedoEdit();

    private void OnCloseTab(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is EditorTab tab)
        {
            this.viewModel?.CloseTab(tab);
        }
    }

    private void OnCopyTable(object? sender, RoutedEventArgs e)
    {
        if (this.hookedEditor != null)
        {
            this.CopyToClipboard(this.hookedEditor.ToTabText());
            if (this.viewModel != null)
            {
                this.viewModel.Status = "Copied " + this.hookedEditor.Name + " as spreadsheet text.";
            }
        }
    }

    private void OnInterpolate(object? sender, RoutedEventArgs e) => this.hookedEditor?.Interpolate();

    private void OnSmooth(object? sender, RoutedEventArgs e) => this.hookedEditor?.Smooth();

    private void OnScale(object? sender, RoutedEventArgs e)
    {
        string? text = this.FindControl<TextBox>("ScaleBox")?.Text;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double factor) &&
            !double.IsNaN(factor) && factor > 0)
        {
            this.hookedEditor?.Scale(factor);
        }
    }

    private void OnHistoryClick(object? sender, RoutedEventArgs e)
    {
        Border? panel = this.FindControl<Border>("HistoryPanel");
        ListBox? list = this.FindControl<ListBox>("HistoryList");
        if (panel == null || list == null)
        {
            return;
        }

        if (panel.IsVisible)
        {
            panel.IsVisible = false;
            return;
        }

        list.Items.Clear();
        IReadOnlyList<string> history = this.hookedEditor?.History ?? Array.Empty<string>();
        for (int i = 0; i < history.Count; i++)
        {
            string label = history[i];
            int steps = i + 1;
            ListBoxItem item = new() { Content = "Undo " + steps + " edit(s): " + label, Tag = steps };
            item.DoubleTapped += (_, _) =>
            {
                this.hookedEditor?.UndoSteps(steps);
                panel.IsVisible = false;
            };
            list.Items.Add(item);
        }

        panel.IsVisible = true;
    }

    private void OnLiveToggleClick(object? sender, RoutedEventArgs e)
    {
        ToggleButton? live = this.FindControl<ToggleButton>("Live");
        if (live?.IsChecked == true)
        {
            this.OnLiveOn(sender, e);
        }
        else
        {
            this.OnLiveOff(sender, e);
        }
    }

    private void OnApplyPatch(object? sender, RoutedEventArgs e) => this.viewModel?.Patch?.Apply();

    private void OnRevertPatch(object? sender, RoutedEventArgs e) => this.viewModel?.Patch?.Revert();

    private void OnCompareStock(object? sender, RoutedEventArgs e) => _ = this.viewModel?.CompareToStockAsync();

    private void OnClearCompare(object? sender, RoutedEventArgs e) => this.viewModel?.ClearComparison();

    private async void OnCompare(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top || this.viewModel == null)
        {
            return;
        }

        FilePickerOpenOptions options = new()
        {
            Title = "Compare with a BIN of the same size",
            AllowMultiple = false,
            FileTypeFilter = new List<FilePickerFileType> { new("BIN files") { Patterns = new[] { "*.bin" } } },
        };

        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(options);
        if (files.Count > 0)
        {
            _ = this.viewModel.CompareAsync(files[0].Path.LocalPath);
        }
    }

    private void OnWorkbench(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel != null)
        {
            CompareWorkbenchWindow workbench = new(this.viewModel);
            workbench.Show(TopLevel.GetTopLevel(this) as Window);
        }
    }

    private void OnHexView(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel != null)
        {
            HexWindow hex = new(this.viewModel, () =>
            {
                this.viewModel!.IsDirty = true;    // the hex view wrote bytes; Save As puts them on disk
                this.RefreshCellTexts();
            });
            hex.Show(TopLevel.GetTopLevel(this) as Window);
        }
    }

    private void OnLogMap(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel?.CurrentProject is not { } project || this.hookedEditor == null)
        {
            return;
        }

        List<string> logs = Directory.Exists(project.LogsFolder)
            ? Directory.GetFiles(project.LogsFolder, "*.csv").OrderByDescending(File.GetLastWriteTime).ToList()
            : new List<string>();
        LogMapWindow map = new(new LogMapViewModel(this.hookedEditor), logs);
        map.Show(TopLevel.GetTopLevel(this) as Window);
    }

    private void OnVeWizard(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel?.CurrentProject is not { } project || this.hookedEditor == null)
        {
            return;
        }

        List<string> logs = Directory.Exists(project.LogsFolder)
            ? Directory.GetFiles(project.LogsFolder, "*.csv").OrderByDescending(File.GetLastWriteTime).ToList()
            : new List<string>();
        VeWizardWindow wizard = new(new VeWizardViewModel(this.hookedEditor), logs);
        wizard.Show(TopLevel.GetTopLevel(this) as Window);
    }

    private void OnEditDefinition(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel != null && this.hookedEditor != null)
        {
            DefinitionEditorWindow editor = new(this.viewModel, DefinitionDraft.From(this.hookedEditor.Table));
            editor.Show(TopLevel.GetTopLevel(this) as Window);
        }
    }

    private void OnNewTable(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel?.BinData == null)
        {
            this.viewModel.Status = "Open a BIN first, then a new table can be described for it.";
            return;
        }

        DefinitionEditorWindow editor = new(this.viewModel,
            DefinitionDraft.Blank(this.viewModel.SelectedNode?.Table?.Category ?? "Other"));
        editor.Show(TopLevel.GetTopLevel(this) as Window);
    }

    private void OnSaveDefinition(object? sender, RoutedEventArgs e) => _ = this.viewModel?.SaveMyDefinitionAsync();

    private void OnSwap(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel == null)
        {
            return;
        }

        SwapSegmentsWindow swap = new(this.viewModel, this.DonorChoices());
        swap.Show(TopLevel.GetTopLevel(this) as Window);
    }

    private void OnUndoSwap(object? sender, RoutedEventArgs e) => _ = this.viewModel?.UndoSwapAsync();

    private void OnSegmentFiles(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel?.BinData == null)
        {
            if (this.viewModel != null)
            {
                this.viewModel.Status = "Open a BIN first.";
            }

            return;
        }

        SegmentFilesWindow window = new(this.viewModel);
        window.Show(TopLevel.GetTopLevel(this) as Window);
    }

    private void OnFindTables(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel == null)
        {
            return;
        }

        FindTablesWindow find = new(this.viewModel, this.DonorChoices());
        find.Show(TopLevel.GetTopLevel(this) as Window);
    }

    private void OnUndoCopy(object? sender, RoutedEventArgs e) => _ = this.viewModel?.UndoCopyBackAsync();

    private void OnChangeLog(object? sender, RoutedEventArgs e)
    {
        if (this.viewModel?.ChangeLogPath is not { } path)
        {
            return;
        }

        string text = File.Exists(path)
            ? File.ReadAllText(path)
            : "No edits recorded yet. Every edit, undo and save lands in " + path + ".";
        TextWindow changeLog = new("Change log - " + System.IO.Path.GetFileName(path), text);
        changeLog.Show(TopLevel.GetTopLevel(this) as Window);
    }

    private async void OnExportNotes(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top || this.viewModel == null)
        {
            return;
        }

        FilePickerSaveOptions options = new()
        {
            Title = "Export the tune notes",
            SuggestedFileName = "notes.txt",
            FileTypeChoices = new List<FilePickerFileType> { new("Text files") { Patterns = new[] { "*.txt" } } },
        };

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(options);
        if (file != null)
        {
            _ = this.viewModel.ExportNotesAsync(file.Path.LocalPath);
        }
    }

    /// <summary>The project's BINs plus the stock folder: donors for a swap, references for table copying.</summary>
    internal IReadOnlyList<(string Path, string Label)> DonorChoices()
    {
        List<(string, string)> choices = new();
        if (this.viewModel?.CurrentProject is { } project)
        {
            foreach ((string folder, string label) in new[] { (project.ReadsFolder, "reads"), (project.ProjectFolder, "project"), (project.EditsFolder, "edits") })
            {
                if (!Directory.Exists(folder))
                {
                    continue;
                }

                foreach (string file in Directory.GetFiles(folder, "*.bin"))
                {
                    choices.Add((file, System.IO.Path.GetFileName(file) + " (" + label + ")"));
                }
            }
        }

        if (Directory.Exists(StockBins.Folder))
        {
            foreach (string file in Directory.GetFiles(StockBins.Folder, "*.bin"))
            {
                choices.Add((file, System.IO.Path.GetFileName(file) + " (stock)"));
            }
        }

        return choices;
    }

    /// <summary>True when it is fine to close (no unsaved edits, or the person says discard). The shell asks on close.</summary>
    public Task<bool> ConfirmDiscardAsync()
    {
        if (this.viewModel is not { IsDirty: true })
        {
            return Task.FromResult(true);
        }

        Window? window = TopLevel.GetTopLevel(this) as Window;
        if (window == null)
        {
            return Task.FromResult(true);
        }

        QuestionWindow question = new QuestionWindow(
            "Unsaved tuning edits",
            this.viewModel.BinName + " has edits that are not saved. Close anyway and lose them?");
        return question.ShowDialog<bool>(window);
    }
}
