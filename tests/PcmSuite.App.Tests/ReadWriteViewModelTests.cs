using PcmHacking;
using PcmSuite.App.Pages.ReadWrite;
using PcmSuite.App.Services;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The Read and write page's view model: what it needs before it will talk to the PCM, how it lists the project's files,
/// and how it guards a write. The operations themselves run on PCM Hammer's ReadManager and WriteManager with PCM
/// Hammer's MockDevice standing in for the interface; a full read takes the mock minutes, so the end-to-end flash
/// sequence is bench work and the tests here check the orchestration around it.
/// </summary>
[Collection("scratch folders")]
public class ReadWriteViewModelTests : IDisposable
{
    private readonly string scratch;
    private readonly string? oldData;
    private readonly string? oldDocs;

    public ReadWriteViewModelTests()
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

    private static DeviceSelection MockSelection() => new DeviceSelection(
        DeviceConfiguration.Constants.DeviceCategorySerial, string.Empty, MockPort.PortName, MockDevice.DeviceType);

    private static (AppLog Log, ConnectionService Connection, BusLease Lease, ProjectService Projects) MakeServices()
    {
        AppLog log = new AppLog();
        return (log, new ConnectionService(log), new BusLease(log), new ProjectService());
    }

    private static async Task<ReadWriteViewModel> ConnectedViewModel(AppLog log, ConnectionService connection, BusLease lease, ProjectService projects)
    {
        Assert.True(await connection.ConnectAsync(MockSelection()));
        ReadWriteViewModel viewModel = new ReadWriteViewModel(log, connection, lease, projects);
        return viewModel;
    }

    private static async Task<ReadWriteViewModel> ConnectedViewModelWithProject()
    {
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService projects) = MakeServices();
        projects.Open(projects.Create(new ProjectInfo { Name = "Commodore VT" }));
        ReadWriteViewModel viewModel = await ConnectedViewModel(log, connection, lease, projects);
        return viewModel;
    }

    [Fact]
    public async Task Read_WithNoConnection_DoesNothing()
    {
        (AppLog log, ConnectionService _, BusLease lease, ProjectService projects) = MakeServices();
        ReadWriteViewModel viewModel = new ReadWriteViewModel(log, new ConnectionService(log), lease, projects);

        await viewModel.ReadCommand.ExecuteAsync(null);

        Assert.False(viewModel.Busy);
        Assert.Empty(viewModel.ProjectFiles);
    }

    [Fact]
    public async Task Read_WithNoProjectOpen_SaysSo()
    {
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService _) = MakeServices();
        Assert.True(await connection.ConnectAsync(MockSelection()));
        ReadWriteViewModel viewModel = new ReadWriteViewModel(log, connection, lease, new ProjectService());

        await viewModel.ReadCommand.ExecuteAsync(null);

        Assert.Contains("Open a project first", viewModel.Status);
        Assert.False(viewModel.Busy);
    }

    [Fact]
    public async Task Verify_WithNoFileChosen_DoesNothing()
    {
        ReadWriteViewModel viewModel = await ReadWriteViewModelTests.ConnectedViewModelWithProject();

        await viewModel.VerifyCommand.ExecuteAsync(null);

        Assert.False(viewModel.Busy);
    }

    [Fact]
    public async Task Write_WithNoWriteTypeChosen_DoesNothing()
    {
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService projects) = MakeServices();
        projects.Open(projects.Create(new ProjectInfo { Name = "Commodore VT" }));
        File.WriteAllText(Path.Combine(projects.Project!.ReadsFolder, "PCM_Read_20260101_010101.bin"), "a read");
        ReadWriteViewModel viewModel = await ReadWriteViewModelTests.ConnectedViewModel(log, connection, lease, projects);
        viewModel.SelectedFile = viewModel.ProjectFiles.First();

        await viewModel.WriteCommand.ExecuteAsync(null);

        Assert.False(viewModel.Busy);
    }

    [Fact]
    public async Task Write_DecliningThePowerOnQuestion_AbortsBeforeTouchingThePcm()
    {
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService projects) = MakeServices();
        projects.Open(projects.Create(new ProjectInfo { Name = "Commodore VT" }));
        File.WriteAllText(Path.Combine(projects.Project!.ReadsFolder, "PCM_Read_20260101_010101.bin"), "a read");
        ReadWriteViewModel viewModel = await ReadWriteViewModelTests.ConnectedViewModel(log, connection, lease, projects);
        viewModel.SelectedFile = viewModel.ProjectFiles.First();
        viewModel.SelectedWriteType = viewModel.WriteChoices.First(w => w.Type == WriteType.Calibration);
        viewModel.PromptYesNo = (_, _) => Task.FromResult(false);    // the person says no

        await viewModel.WriteCommand.ExecuteAsync(null);

        Assert.False(viewModel.Busy);
        Assert.Equal("Write cancelled.", viewModel.Status);
    }

    [Fact]
    public void ProjectFiles_ListBinsFromReadsAndEdits_NewestFirst_AndFollowsTheProject()
    {
        (AppLog log, ConnectionService _, BusLease lease, ProjectService projects) = MakeServices();
        ProjectInfo project = projects.Create(new ProjectInfo { Name = "Commodore VT" });
        projects.Open(project);

        // Older read, newer edit, and a stray non-BIN that must not be listed.
        string read = Path.Combine(project.ReadsFolder, "PCM_Read_20260101_010101.bin");
        string edit = Path.Combine(project.EditsFolder, "Commodore_VT_v1.bin");
        File.WriteAllText(read, "older read");
        File.WriteAllText(edit, "newer tune");
        File.WriteAllText(Path.Combine(project.ReadsFolder, "notes.txt"), "not a bin");
        File.SetLastWriteTime(read, new DateTime(2026, 1, 1));
        File.SetLastWriteTime(edit, new DateTime(2026, 6, 1));
        ReadWriteViewModel viewModel = new ReadWriteViewModel(log, new ConnectionService(log), lease, projects);

        Assert.Equal(2, viewModel.ProjectFiles.Count);
        Assert.Equal("Commodore_VT_v1.bin", viewModel.ProjectFiles[0].Name);    // newest first
        Assert.Equal("edits", viewModel.ProjectFiles[0].Folder);
        Assert.Equal("PCM_Read_20260101_010101.bin", viewModel.ProjectFiles[1].Name);

        // Open a different project: the list follows it.
        ProjectInfo other = projects.Create(new ProjectInfo { Name = "Test Truck" });
        projects.Open(other);
        Assert.Empty(viewModel.ProjectFiles);
    }

    [Fact]
    public async Task CheckChecksums_RejectsAFileItCannotIdentify_AndReportsIt()
    {
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService projects) = MakeServices();
        projects.Open(projects.Create(new ProjectInfo { Name = "Commodore VT" }));
        ReadWriteViewModel viewModel = await ReadWriteViewModelTests.ConnectedViewModel(log, connection, lease, projects);

        string bad = Path.Combine(projects.Project!.ReadsFolder, "bad.bin");
        File.WriteAllBytes(bad, new byte[] { 0x90, 0x00, 0x00, 0x00 });    // not an image PCM Hammer knows
        viewModel.RefreshFilesCommand.Execute(null);
        viewModel.SelectedFile = viewModel.ProjectFiles.First(f => f.Path == bad);

        await viewModel.CheckChecksumsCommand.ExecuteAsync(null);

        Assert.Contains("failed validation", viewModel.Status);
        Assert.False(viewModel.Busy);
    }

    // ── The operation log ────────────────────────────────────────────

    [Fact]
    public void OperationLog_FollowsTheEngines_AndStaysBounded()
    {
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService projects) = MakeServices();
        ReadWriteViewModel viewModel = new ReadWriteViewModel(log, connection, lease, projects);

        for (int n = 0; n < ReadWriteViewModel.OperationLogLines + 50; n++)
        {
            log.AddDebugMessage("line " + n);
        }

        Assert.Equal(ReadWriteViewModel.OperationLogLines, viewModel.OperationLog.Count);    // bounded
        Assert.Equal("line 50", viewModel.OperationLog[0].Message);              // the oldest survivors
        Assert.Equal("line " + (ReadWriteViewModel.OperationLogLines + 49), viewModel.OperationLog[^1].Message);
        Assert.True(viewModel.OperationLog[^1].IsDebug);
    }

    [Fact]
    public async Task AnOperation_StartsTheLogClean()
    {
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService projects) = MakeServices();
        projects.Open(projects.Create(new ProjectInfo { Name = "Commodore VT" }));
        ReadWriteViewModel viewModel = new ReadWriteViewModel(log, connection, lease, projects);
        log.AddUserMessage("stale line from earlier");

        // A read with nothing connected returns at once; the log still starts clean for the next operation.
        await viewModel.ReadCommand.ExecuteAsync(null);
        viewModel.BeginOperationLog();
        Assert.Empty(viewModel.OperationLog);

        log.AddUserMessage("fresh line");
        Assert.Single(viewModel.OperationLog);
    }
}
