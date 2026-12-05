using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using PcmHacking;
using PcmSuite.App.Pages.Log;
using PcmSuite.App.Pages.ReadWrite;
using PcmSuite.App.Pages.Tune;
using PcmSuite.App.Pages.Vehicle;
using PcmSuite.App.Services;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The Tune page, section A (open, view, save): a BIN from the project opens with its XDF, the table tree and the
/// read-only grid show it, Save As corrects the checksums and shows the GM check, and the saved BIN hands over to the
/// Read and write page. Everything runs on synthetic files (a checksum-valid P01 image and an XDF written by the
/// engine's own writer), so no real tune is ever touched.
/// </summary>
[Collection("scratch folders")]
public class TunePageTests : IDisposable
{
    private readonly string scratch;
    private readonly string? oldData;
    private readonly string? oldDocs;

    public TunePageTests()
    {
        this.scratch = Path.Combine(Path.GetTempPath(), "PcmSuiteAppTests", Guid.NewGuid().ToString("N"));
        this.oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        this.oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", Path.Combine(this.scratch, "data"));
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", Path.Combine(this.scratch, "docs"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.oldDocs);
    }

    // ── Fixtures: a checksum-valid synthetic P01 and a real XDF from the engine's writer ──

    private const uint OsId = 12212156;

    // Plausible GM part numbers for the seven calibration segments, in table order (as the Tuner's own tests use).
    private static readonly uint[] CalibrationParts = { 12587601, 12587602, 12587604, 12587605, 12587606, 12587607, 12587608 };

    /// <summary>A made-up P01 whose OS table, calibration part numbers and checksums are valid (the same layout the
    /// Tuner's own synthetic PCM builder uses), with the part number in ASCII so XDF auto-detect can match an XDF by
    /// name.</summary>
    internal static byte[] SyntheticP01()
    {
        byte[] image = new byte[512 * 1024];
        new Random((int)OsId).NextBytes(image);                       // the operating system code

        byte[] calibration = new byte[0x20000 - 0x4000];
        new Random(7).NextBytes(calibration);                         // the factory area
        Array.Copy(calibration, 0, image, 0x4000, calibration.Length);

        image[0x1FFFE] = 0x4A; image[0x1FFFF] = 0xFC;                 // what PCM Hammer takes for a P01
        image[0x7FFFE] = 0x4A; image[0x7FFFF] = 0xFC;

        WriteUInt32(image, 0x504, OsId);

        // Segment 0 is the whole image (its checksum is at 0x500); the others are calibration inside the factory area,
        // each carrying a plausible GM part number four bytes in (what the GM check reads).
        (uint Start, uint End)[] segments =
        {
            (0, 512 * 1024u - 1), (0x8000, 0xFFFF), (0x10000, 0x13FFF), (0x14000, 0x17FFF),
            (0x18000, 0x19FFF), (0x1A000, 0x1BFFF), (0x1C000, 0x1DFFF), (0x1E000, 0x1FFDF),
        };
        for (int s = 0; s < segments.Length; s++)
        {
            WriteUInt32(image, 0x50C + s * 8, segments[s].Start);
            WriteUInt32(image, 0x50C + s * 8 + 4, segments[s].End);
        }

        for (int i = 1; i < segments.Length; i++)
        {
            WriteUInt32(image, (int)segments[i].Start + 4, CalibrationParts[i - 1]);
        }

        Encoding.ASCII.GetBytes(OsId.ToString()).CopyTo(image, 0x100);
        ChecksumCalculator.CorrectSegmentTable(image);
        return image;
    }

    private static void WriteUInt32(byte[] image, int at, uint value)
    {
        image[at] = (byte)(value >> 24);
        image[at + 1] = (byte)(value >> 16);
        image[at + 2] = (byte)(value >> 8);
        image[at + 3] = (byte)value;
    }

    internal static TableDefinition VeTable() => new()
    {
        Name = "B0101 - Main VE Table",
        Description = "Volumetric efficiency. RPM across, MAP down.",
        Category = "Airflow",
        SubCategory = "Fuel",
        Address = 0x8360,
        Rows = 3,
        Columns = 4,
        ElementBits = 16,
        ZUnits = "g*K/kPa",
        DecimalPlaces = 4,
        ScalingEquation = "X*0.0001953125",
        XUnits = "RPM",
        XLabels = new List<string> { "400", "800", "1200", "1600" },
        XLabelsAreReal = true,
        YUnits = "MAP (kPa)",
        YLabels = new List<string> { "15", "20", "25" },
        YLabelsAreReal = true,
    };

    /// <summary>A project with the synthetic BIN and a matching XDF in its folder (the XDF name carries the part
    /// number the BIN contains, which is how auto-detect finds it).</summary>
    internal (ProjectService Projects, ProjectInfo Project, string BinPath) MakeProject()
    {
        ProjectService projects = new();
        ProjectInfo project = projects.Create(new ProjectInfo { Name = "Tune test" });
        projects.Open(project);
        project.EnsureFolders();

        string binPath = Path.Combine(project.ProjectFolder, "Test tune 12212156.bin");
        File.WriteAllBytes(binPath, SyntheticP01());
        XdfWriter.Write(
            Path.Combine(project.ProjectFolder, "OS 12212156 test.xdf"),
            new[] { VeTable() },
            "OS 12212156 test",
            "A test definition.",
            512 * 1024);
        return (projects, project, binPath);
    }

    private static async Task<TuneViewModel> LoadedViewModel(ProjectInfo project)
    {
        TuneViewModel viewModel = new TuneViewModel { ShowProjectControls = false };
        await viewModel.OpenProjectAsync(project);   // opens the project's best BIN with its XDF
        return viewModel;
    }

    // ── The flows ─────────────────────────────────────────────────

    [Fact]
    public async Task OpeningTheProject_OpensItsBin_AutoDetectsTheXdf_AndListsItsTables()
    {
        (_, ProjectInfo project, string binPath) = this.MakeProject();

        TuneViewModel viewModel = await LoadedViewModel(project);

        Assert.Equal(Path.GetFileName(binPath), viewModel.BinName);
        Assert.Contains("auto-detected", viewModel.XdfName);
        Assert.NotEmpty(viewModel.Categories);                 // the table tree is filled
        Assert.Null(viewModel.SelectedNode);

        // Selecting the table builds its editor: one open tab, values formatted in the table's units.
        ParameterNode node = FindTableNode(viewModel.Categories);
        viewModel.SelectedNode = node;
        Assert.NotNull(viewModel.Editor);
        Assert.Single(viewModel.OpenTabs);
        Assert.Equal(3, viewModel.Editor!.Rows);
        Assert.Equal(4, viewModel.Editor.Columns);
        Assert.True(double.TryParse(viewModel.Editor.CellText(0, 0), NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            "the cell text should be the table's scaled number, not a placeholder");
    }

    [Fact]
    public async Task SavingAs_CorrectsTheChecksums_ShowsTheGmCheck_AndHandsTheFileOver()
    {
        (ProjectService projects, ProjectInfo project, _) = this.MakeProject();
        TuneViewModel viewModel = await LoadedViewModel(project);

        string savePath = Path.Combine(project.EditsFolder, viewModel.SuggestedSaveName());
        await viewModel.SaveAsAsync(savePath);

        Assert.True(File.Exists(savePath), "the saved BIN should be in the project's edits folder");
        Assert.Contains("Saved as", viewModel.Status);
        Assert.NotNull(viewModel.GmCheck);                     // the GM check is shown with the save
        Assert.Equal(savePath, viewModel.ReadyToFlashPath);    // checksums valid, so the file may be flashed

        // The hand-off: the Read and write page takes the file and selects it for writing.
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        ReadWriteViewModel readWrite = new ReadWriteViewModel(log, connection, new BusLease(log), projects);
        readWrite.HandOffBin(savePath);
        Assert.Equal(savePath, readWrite.SelectedFile?.Path);
        Assert.Contains("handed over", readWrite.Status);
    }

    [Fact]
    public async Task ThePage_ShowsTheTree_TheGrid_AndTheGmBanner()
    {
        (_, ProjectInfo project, _) = this.MakeProject();
        TuneViewModel viewModel = await LoadedViewModel(project);
        viewModel.SelectedNode = FindTableNode(viewModel.Categories);

        string savePath = Path.Combine(project.EditsFolder, viewModel.SuggestedSaveName());
        await viewModel.SaveAsAsync(savePath);

        (bool TreeBound, int CellBoxes, string? SaveName, string BannerText) shown =
            HeadlessUi.Session.Dispatch(
                () =>
                {
                    TunePage page = new TunePage { DataContext = viewModel };
                    Window window = new Window { Content = page, Width = 1300, Height = 900 };
                    window.Show();
                    window.UpdateLayout();

                    TreeView tree = page.GetLogicalDescendants().OfType<TreeView>().Single();
                    ContentControl gridHost = page.GetLogicalDescendants().OfType<ContentControl>()
                        .First(c => c.Name == "GridHost");
                    Grid grid = (Grid)gridHost.Content!;
                    int cellBoxes = grid.Children.OfType<TextBox>().Count();
                    TextBox? saveName = page.GetLogicalDescendants().OfType<TextBox>()
                        .First(t => t.Name == "SaveNameBox");

                    // The GM banner: visible with the summary after a save (the synthetic BIN checks out as stock).
                    string[] gmTexts = page.GetLogicalDescendants().OfType<TextBlock>()
                        .Select(t => t.Text)
                        .Where(text => text != null && text.Contains("GM check"))
                        .Select(text => text!)
                        .ToArray();

                    bool treeBound = ReferenceEquals(tree.ItemsSource, viewModel.Categories);

                    window.Close();
                    return (treeBound, cellBoxes, saveName.Text, string.Join(" || ", gmTexts));
                },
                CancellationToken.None).GetAwaiter().GetResult();

        Assert.True(shown.TreeBound);    // the tree is bound to the session's categories
        Assert.Equal(3 * 4, shown.CellBoxes);                  // the twelve value cells (headings are text, not boxes)
        Assert.EndsWith(".bin", shown.SaveName);               // the saved-BIN name is suggested
        Assert.Contains("GM check:", shown.BannerText);
    }

    [Fact]
    public async Task ATablesDetails_AreTheHoverTipOnItsNameInTheTree_NotABlockUnderTheTable()
    {
        (_, ProjectInfo project, _) = this.MakeProject();
        TuneViewModel viewModel = await LoadedViewModel(project);

        (string? Tip, string Name, string Expected, bool DetailsBlock) shown = HeadlessUi.Session.Dispatch(
            () =>
            {
                TunePage page = new TunePage { DataContext = viewModel };
                Window window = new Window { Content = page, Width = 1300, Height = 900 };
                window.Show();
                window.UpdateLayout();

                // Nothing on the page shows the engine's Details text any more.
                bool detailsBlock = page.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Text != null && t.Text.Contains("Address:"));

                // Expand the folders down to the first table, then read the hover tip off its own row.
                TreeView tree = page.GetLogicalDescendants().OfType<TreeView>().Single();
                ParameterNode table = FindTableNode(viewModel.Categories);
                TreeViewItem? row = null;
                for (int round = 0; round < 10 && row == null; round++)
                {
                    foreach (TreeViewItem item in tree.GetLogicalDescendants().OfType<TreeViewItem>())
                    {
                        if (item.DataContext is ParameterNode node && node.Table == null &&
                            node.Children.Any(c => ReferenceEquals(c, table) || HasTable(c)))
                        {
                            item.IsExpanded = true;
                        }
                    }

                    window.UpdateLayout();
                    row = tree.GetLogicalDescendants().OfType<TreeViewItem>()
                        .FirstOrDefault(i => ReferenceEquals(i.DataContext, table));
                }

                Assert.NotNull(row);
                StackPanel rowPanel = row.GetVisualDescendants().OfType<StackPanel>()
                    .First(p => p.Children.OfType<TextBlock>().Any(t => t.Text == table.Name));
                string? tip = ToolTip.GetTip(rowPanel) as string;
                window.Close();
                return (tip, table.Name, table.TooltipText, detailsBlock);
            },
            CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal(shown.Expected, shown.Tip);
        Assert.StartsWith(shown.Name, shown.Tip ?? "");                    // the tip is the table's own details
        Assert.Contains("Address:", shown.Tip ?? "");
        Assert.False(shown.DetailsBlock);

        await viewModel.CheckChecksumsAsync();
        string? reportTip = HeadlessUi.Session.Dispatch(
            () =>
            {
                TunePage page = new TunePage { DataContext = viewModel };
                Window window = new Window { Content = page, Width = 1300, Height = 900 };
                window.Show();
                page.KeepReport();
                TextBlock status = page.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "StatusText");
                string? tip = ToolTip.GetTip(status) as string;
                window.Close();
                return tip;
            },
            CancellationToken.None).GetAwaiter().GetResult();
        Assert.Equal(viewModel.Details + " (hover here after Save As or a checksum check to see this again)", reportTip);
    }

    [Fact]
    public async Task TheSegmentFilesWindow_ListsTheCalibrationSegments_AndThePageOffersIt()
    {
        (_, ProjectInfo project, _) = this.MakeProject();
        TuneViewModel viewModel = await LoadedViewModel(project);

        (int Rows, string Heading, bool PageHasButton) shown = HeadlessUi.Session.Dispatch(
            () =>
            {
                SegmentFilesWindow window = new(viewModel);
                window.Show();
                window.UpdateLayout();

                ListBox list = window.GetLogicalDescendants().OfType<ListBox>().Single();
                int rows = (list.ItemsSource as System.Collections.IEnumerable)?.Cast<object>().Count() ?? 0;
                string heading = window.GetLogicalDescendants().OfType<TextBlock>()
                    .First(t => t.Name == "Heading").Text ?? "";

                TunePage page = new TunePage { DataContext = viewModel };
                Window pageWindow = new Window { Content = page, Width = 1300, Height = 900 };
                pageWindow.Show();
                pageWindow.UpdateLayout();
                bool hasButton = page.GetLogicalDescendants().OfType<Button>()
                    .Any(b => b.Name == "SegmentFilesB");

                pageWindow.Close();
                window.Close();
                return (rows, heading, hasButton);
            },
            CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal(7, shown.Rows);    // the whole-image entry is not offered
        Assert.Contains(viewModel.BinName, shown.Heading);
        Assert.True(shown.PageHasButton, "the Tune page should offer Segment files...");
    }

    // ── Section D: the extras ──────────────────────────────────────

    [Fact]
    public async Task TheVeWizard_ProposesCorrections_FromALog_AndAppliesThem()
    {
        (_, ProjectInfo project, _) = this.MakeProject();
        TuneViewModel viewModel = await LoadedViewModel(project);
        viewModel.SelectedNode = FindTableNode(viewModel.Categories);
        ValueEditorViewModel editor = viewModel.Editor!;
        double before = editor.Scaled(0, 0);

        // A log with three passes through the table's first cell (400 RPM, 15 kPa), all reading 12.0 air/fuel
        // against the 14.7 target: the proposal for that cell is the average correction.
        List<string> rows = new();
        for (int i = 0; i < 3; i++)
        {
            rows.Add($"2026-01-0{1 + i}T00:00:00Z, {i + 1}, 400, 15, 12.0");
        }

        string csvPath = Path.Combine(project.LogsFolder, "drive.csv");
        File.WriteAllLines(csvPath, new[]
        {
            "Time, Row, PID 000C: Engine Speed (RPM), PID 0011: MAP Sensor (kPa), Wideband (AFR)",
        }.Concat(rows));

        VeWizardViewModel wizard = new VeWizardViewModel(editor);
        await wizard.LoadAsync(csvPath);
        Assert.True(wizard.RpmIndex >= 0, "the engine speed column should be found");
        Assert.True(wizard.LoadIndex >= 0, "the load column should be found");
        Assert.True(wizard.ValueIndex >= 0, "the measurement column should be found");

        wizard.MinSamples = 2;
        wizard.MaxChange = 20;
        wizard.Calculate();

        VeCellResult proposal = Assert.Single(wizard.Results);
        Assert.Equal(0, proposal.Row);
        Assert.Equal(0, proposal.Column);
        Assert.NotEqual(before, proposal.NewScaled);

        Assert.True(wizard.Apply() > 0);
        Assert.NotEqual(before, editor.Scaled(0, 0));
        Assert.True(viewModel.IsDirty);

        // One undoable edit: undo puts the original value back.
        viewModel.UndoEdit();
        Assert.Equal(before, editor.Scaled(0, 0));
    }

    [Fact]
    public async Task TheDefinitionEditor_RenamesATable_InTheSessionDefinition()
    {
        (_, ProjectInfo project, _) = this.MakeProject();
        TuneViewModel viewModel = await LoadedViewModel(project);
        viewModel.SelectedNode = FindTableNode(viewModel.Categories);

        bool applied = false;
        HeadlessUi.Session.Dispatch(
            () =>
            {
                DefinitionEditorWindow editor = new(viewModel, DefinitionDraft.From(viewModel.Editor!.Table));
                editor.Show();
                editor.FindControl<TextBox>("NameBox")!.Text = "B0101 - Renamed Table";
                applied = editor.TryApply();
                editor.Close();
            },
            CancellationToken.None).GetAwaiter().GetResult();

        Assert.True(applied);
        Assert.True(TunePageTests.HasTableNamed(viewModel.Categories, "B0101 - Renamed Table"),
            "the session's definition should carry the renamed table");
    }

    private static bool HasTableNamed(System.Collections.ObjectModel.ObservableCollection<ParameterNode> nodes, string name)
    {
        foreach (ParameterNode node in nodes)
        {
            if (node.Table != null && node.Table.Name == name)
            {
                return true;
            }

            if (node.Children.Count > 0 && HasTableNamed(node.Children, name))
            {
                return true;
            }
        }

        return false;
    }

    [Fact]
    public async Task TheHexView_WritesBytes_IntoTheBin_AndUndoesThem()
    {
        (_, ProjectInfo project, string binPath) = this.MakeProject();
        TuneViewModel viewModel = await LoadedViewModel(project);
        byte[] original = File.ReadAllBytes(binPath);

        int edits = 0;
        HeadlessUi.Session.Dispatch(
            () =>
            {
                HexWindow hex = new(viewModel, () => edits++);

                hex.WriteBytes("0x8360", "AB CD");
                Assert.Equal(0xAB, viewModel.BinData![0x8360]);
                Assert.Equal(0xCD, viewModel.BinData[0x8361]);
                Assert.Equal(1, edits);    // the page was told, so it can mark the BIN dirty and refresh its cells

                Assert.True(hex.UndoLast());
                Assert.Equal(original[0x8360], viewModel.BinData[0x8360]);
                Assert.Equal(original[0x8361], viewModel.BinData[0x8361]);
                Assert.Equal(2, edits);    // and told again about the take-back
                Assert.False(hex.UndoLast());    // nothing left to undo
                hex.Close();
            },
            CancellationToken.None).GetAwaiter().GetResult();
    }

    private static bool HasTable(ParameterNode node) =>
        node.Table != null || node.Children.Any(HasTable);

    private static ParameterNode FindTableNode(System.Collections.ObjectModel.ObservableCollection<ParameterNode> nodes)
    {
        foreach (ParameterNode node in nodes)
        {
            if (node.Table != null)
            {
                return node;
            }

            if (node.Children.Count > 0)
            {
                try
                {
                    return FindTableNode(node.Children);
                }
                catch (InvalidOperationException)
                {
                    // keep looking through the other branches
                }
            }
        }

        throw new InvalidOperationException("the loaded XDF produced no table nodes");
    }

    // ── Section B: editing ─────────────────────────────────────────

    [Fact]
    public async Task EditingACell_ThroughThePage_ReachesTheBin_UndoAndRedoWork()
    {
        (_, ProjectInfo project, _) = this.MakeProject();
        TuneViewModel viewModel = await LoadedViewModel(project);
        viewModel.SelectedNode = FindTableNode(viewModel.Categories);
        ValueEditorViewModel editor = viewModel.Editor!;
        double before = editor.Scaled(0, 0);

        (bool PageShowsIt, bool Dirty, bool CanUndo, double After) shown = HeadlessUi.Session.Dispatch(
            () =>
            {
                TunePage page = new TunePage { DataContext = viewModel };
                Window window = new Window { Content = page, Width = 1300, Height = 900 };
                window.Show();
                window.UpdateLayout();

                // Type a value into the first cell: the page commits it through the engine, the BIN takes it and the
                // cell (hooked to the engine's DataChanged) shows the formatted result.
                double newValue = before + 1;
                Assert.True(editor.TryCommit(0, 0, newValue.ToString("0.####", CultureInfo.InvariantCulture), out _));
                string expectedText = editor.CellText(0, 0);
                TextBox firstCell = page.Cells[0, 0];
                string shownText = firstCell.Text ?? "";
                Assert.True(shownText == expectedText,
                    "the page's cell did not follow the edit: it shows '" + shownText + "', the engine says '" + expectedText + "'");

                window.Close();
                return (shownText == expectedText, viewModel.IsDirty, editor.CanUndo, editor.Scaled(0, 0));
            },
            CancellationToken.None).GetAwaiter().GetResult();

        Assert.True(shown.PageShowsIt, "the page's cell did not follow the edit");
        Assert.True(shown.Dirty);            // the shell warns on close while this is set
        Assert.True(shown.CanUndo);
        Assert.NotEqual(before, shown.After);

        // Undo puts the old value back, on the page as well as in the BIN.
        viewModel.UndoEdit();
        Assert.Equal(before, editor.Scaled(0, 0));
    }

    // ── Section C: compare ─────────────────────────────────────────

    [Fact]
    public async Task ComparingWithAnotherBin_MarksTheChangedCells()
    {
        (_, ProjectInfo project, string binPath) = this.MakeProject();
        TuneViewModel viewModel = await LoadedViewModel(project);
        viewModel.SelectedNode = FindTableNode(viewModel.Categories);
        ValueEditorViewModel editor = viewModel.Editor!;

        // A copy of the BIN with one byte of a known table changed: the comparison should see exactly that cell.
        byte[] modified = File.ReadAllBytes(binPath);
        (int start, _) = TuneViewModel.Extent(editor.Table);
        modified[start] = (byte)(modified[start] ^ 0xFF);
        string otherPath = Path.Combine(project.EditsFolder, "other.bin");
        File.WriteAllBytes(otherPath, modified);

        await viewModel.CompareAsync(otherPath);

        Assert.True(viewModel.IsComparing);
        Assert.Equal("other.bin", viewModel.ReferenceName);

        // The comparison rebuilds the open editor with the reference attached (its changes are only known then).
        ValueEditorViewModel compared = viewModel.Editor!;
        Assert.True(compared.IsChanged(0, 0));
        Assert.NotNull(compared.ReferenceText(0, 0));

        viewModel.ClearComparison();
        Assert.False(viewModel.IsComparing);
        Assert.False(viewModel.Editor!.IsChanged(0, 0));
    }
}

/// <summary>
/// The bridge from the Log page to the Tune page's live cell: the ticked rows' text values read back as numbers, and
/// nothing is live until the Log page is logging.
/// </summary>
[Collection("scratch folders")]
public class LogLiveSourceTests : IDisposable
{
    private readonly string? oldData;
    private readonly string? oldDocs;

    public LogLiveSourceTests()
    {
        this.oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        this.oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        string scratch = Path.Combine(Path.GetTempPath(), "PcmSuiteAppTests", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", Path.Combine(scratch, "data"));
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", Path.Combine(scratch, "docs"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.oldDocs);
    }

    [Fact]
    public async Task TheLogPageReadings_ReachTheTunePage_AsNumbers()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        Assert.True(await connection.ConnectAsync(new DeviceSelection(
            DeviceConfiguration.Constants.DeviceCategorySerial, string.Empty, MockPort.PortName, MockDevice.DeviceType)));
        ProjectService projects = new();
        projects.Open(projects.Create(new ProjectInfo { Name = "Live source" }));
        LogViewModel logPage = new LogViewModel(log, connection, new BusLease(log), projects);
        for (int attempt = 0; attempt < 100 && logPage.Busy; attempt++)
        {
            await Task.Delay(50);
        }

        if (!logPage.IsPrepared)
        {
            await logPage.PrepareCommand.ExecuteAsync(null);
        }

        LogLiveSource source = new LogLiveSource(logPage);
        Assert.False(source.IsLive);    // not logging yet

        ParameterRow row = logPage.LiveRows[0];
        row.Value = "812";
        LiveValue reading = source.Current().First(v => v.Id == row.Id);
        Assert.Equal(812, reading.Value);
        Assert.Equal(row.Name, reading.Name);
    }
}

/// <summary>
/// The Vehicle page's tune-file section: the project's BINs and XDFs are listed there (never on the Tune page), and
/// picking one hands it to the Tune page's engine. The synthetic fixtures come from TunePageTests.
/// </summary>
[Collection("scratch folders")]
public class VehicleTunePickerTests : IDisposable
{
    private readonly string scratch;
    private readonly string? oldData;
    private readonly string? oldDocs;

    public VehicleTunePickerTests()
    {
        this.scratch = Path.Combine(Path.GetTempPath(), "PcmSuiteAppTests", Guid.NewGuid().ToString("N"));
        this.oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        this.oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", Path.Combine(this.scratch, "data"));
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", Path.Combine(this.scratch, "docs"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.oldDocs);
    }

    [Fact]
    public void TheLists_FollowTheProject()
    {
        (ProjectService projects, ProjectInfo project, string binPath) = this.MakeProject();
        VehicleViewModel viewModel = new VehicleViewModel(new AppLog(), new ConnectionService(new AppLog()), new BusLease(new AppLog()), projects);

        TunableBin bin = Assert.Single(viewModel.TunableBins);
        Assert.Equal(Path.GetFileName(binPath), bin.Name);
        Assert.Contains(viewModel.TunableXdfs, xdf => xdf.Name.Contains("12212156"));
    }

    [Fact]
    public async Task PickingABin_RequestsItForTuning_AndSaysWhatIsLoaded()
    {
        (ProjectService projects, _, string binPath) = this.MakeProject();
        VehicleViewModel viewModel = new VehicleViewModel(new AppLog(), new ConnectionService(new AppLog()), new BusLease(new AppLog()), projects);

        string? opened = null;
        viewModel.OpenBinRequested = path =>
        {
            opened = path;
            return Task.CompletedTask;
        };

        viewModel.UseBinCommand.Execute(binPath);
        Assert.Equal(binPath, opened);

        viewModel.NoteTuneState("Test tune.bin", "OS 12212156 test.xdf (auto-detected)");
        Assert.Contains("Test tune.bin", viewModel.TuneStateText);
        Assert.Contains("auto-detected", viewModel.TuneStateText);
    }

    [Fact]
    public async Task PickingAnXdf_RequestsIt()
    {
        (ProjectService projects, _, _) = this.MakeProject();
        VehicleViewModel viewModel = new VehicleViewModel(new AppLog(), new ConnectionService(new AppLog()), new BusLease(new AppLog()), projects);

        string? opened = null;
        viewModel.OpenXdfRequested = path =>
        {
            opened = path;
            return Task.CompletedTask;
        };

        viewModel.SelectedTunableXdf = viewModel.TunableXdfs.First();
        await viewModel.UseXdfCommand.ExecuteAsync(null);
        Assert.Equal(viewModel.SelectedTunableXdf.Path, opened);

        // Without a choice there is nothing to open, and the page says so instead of doing nothing.
        viewModel.SelectedTunableXdf = null;
        opened = null;
        await viewModel.UseXdfCommand.ExecuteAsync(null);
        Assert.Null(opened);
        Assert.Contains("Pick an XDF", viewModel.Status);
    }

    private (ProjectService Projects, ProjectInfo Project, string BinPath) MakeProject()
    {
        ProjectService projects = new();
        ProjectInfo project = projects.Create(new ProjectInfo { Name = "Tune picker test" });
        projects.Open(project);
        project.EnsureFolders();

        string binPath = Path.Combine(project.ProjectFolder, "Picker tune 12212156.bin");
        File.WriteAllBytes(binPath, TunePageTests.SyntheticP01());
        XdfWriter.Write(
            Path.Combine(project.ProjectFolder, "OS 12212156 test.xdf"),
            new[] { TunePageTests.VeTable() },
            "OS 12212156 test",
            "A test definition.",
            512 * 1024);
        return (projects, project, binPath);
    }
}
