using PcmHacking;
using PcmSuite.App.Pages.Vehicle;
using PcmSuite.App.Services;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The Vehicle page's view model: connect (through the picker, which the tests stand in for), see what the PCM is, and put
/// a project around it. PCM Hammer's MockDevice answers every vehicle-details query, so the identity lines can be checked
/// exactly. The save-choice hook is replaced so the per-user configuration is never written, and PCMSUITE_DATA and
/// PCMSUITE_DOCS point at a scratch folder so no real project is touched. Shares the "scratch folders" collection with
/// the other environment-variable tests.
/// </summary>
[Collection("scratch folders")]
public class VehicleViewModelTests : IDisposable
{
    private const string NotReadYet = "(not read yet)";

    private readonly string scratch;
    private readonly string? oldData;
    private readonly string? oldDocs;
    private int saveCalls;

    public VehicleViewModelTests()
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

    private static BusLease QuickLease(AppLog log) => new BusLease(log)
    {
        Attempts = 2,
        RetryDelay = TimeSpan.FromMilliseconds(1),
    };

    private VehicleViewModel MakeViewModel(AppLog? log = null, ConnectionService? connection = null, BusLease? lease = null, ProjectService? projects = null)
    {
        log ??= new AppLog();
        connection ??= new ConnectionService(log);
        VehicleViewModel viewModel = new VehicleViewModel(log, connection, lease ?? QuickLease(log), projects ?? new ProjectService());
        this.saveCalls = 0;
        viewModel.SaveChoice = () => this.saveCalls++;    // never the per-user configuration
        viewModel.PickDevice = () => Task.FromResult<(DeviceSelection, bool)?>((MockSelection(), false));
        return viewModel;
    }

    private ConnectionService? connectedConnection;

    private async Task<VehicleViewModel> ConnectedViewModel()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        VehicleViewModel viewModel = this.MakeViewModel(log, connection, QuickLease(log));
        this.connectedConnection = connection;
        await viewModel.ChooseInterfaceCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsConnected, viewModel.Status);
        return viewModel;
    }

    [Fact]
    public async Task ChooseInterface_Connects_ReadsTheVehicle_AndSavesTheChoice()
    {
        VehicleViewModel viewModel = await this.ConnectedViewModel();

        Assert.Equal("Mock device", viewModel.ConnectionText);
        Assert.Equal("12593358", viewModel.Osid);                        // what the mock PCM answers
        Assert.Equal((uint?)12593358, this.connectedConnection!.OperatingSystemId);    // the whole app now knows the PCM
        Assert.NotEqual(NotReadYet, viewModel.PcmType);
        Assert.Equal("12345ABCDEF123456", viewModel.Vin);                // three blocks of VIN
        Assert.Equal("12345", viewModel.CalibrationId);
        Assert.Equal("23456", viewModel.HardwareId);
        Assert.Equal("123423453456d", viewModel.Serial);                 // three blocks of serial (the mock's reply has one extra byte)
        Assert.Equal("4321", viewModel.Bcc);
        Assert.Equal("123", viewModel.Mec);
        Assert.True(viewModel.Voltage.Length > 0);
        Assert.Equal(1, this.saveCalls);                                 // remembered for the next start

        // The details were just read, so the section opened itself and says what it found.
        Assert.True(viewModel.VehicleDetailsExpanded);
        Assert.StartsWith("This vehicle's PCM — ", viewModel.VehicleDetailsHeaderText);
        Assert.DoesNotContain("not read", viewModel.VehicleDetailsHeaderText);
    }

    [Fact]
    public void AnEmptyAnswer_ShowsAsNotReported_NotAsABlankLine()
    {
        // Asked and answered with nothing: "(not reported)", which is deliberately not the "(not read yet)" of a page
        // whose PCM has not been asked at all.
        Assert.Equal("(not reported)", PcmSuite.App.Pages.Vehicle.VehicleViewModel.Reported(string.Empty));
        Assert.Equal("(not reported)", PcmSuite.App.Pages.Vehicle.VehicleViewModel.Reported("   "));
        Assert.Equal("12212156", PcmSuite.App.Pages.Vehicle.VehicleViewModel.Reported("12212156"));
    }

    [Fact]
    public async Task Disconnect_ClosesTheConnection_AndClearsWhatTheVehicleSaid()
    {
        VehicleViewModel viewModel = await this.ConnectedViewModel();

        await viewModel.DisconnectCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsConnected);
        Assert.Equal("Not connected", viewModel.ConnectionText);
        Assert.Equal(NotReadYet, viewModel.Vin);
        Assert.Equal(NotReadYet, viewModel.Osid);
        Assert.False(viewModel.VehicleDetailsExpanded);    // nothing left to show
        Assert.EndsWith("not read yet", viewModel.VehicleDetailsHeaderText);
    }

    [Fact]
    public async Task Reinitialize_TakesTheLease_SoLoggingPausesAroundIt()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        BusLease lease = QuickLease(log);
        VehicleViewModel viewModel = this.MakeViewModel(log, connection, lease);
        await viewModel.ChooseInterfaceCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsConnected);

        // Logging running while the interface is re-initialized: the lease must pause it first.
        LoggingController controller = new LoggingController(connection.Vehicle!, osid: 12221588, log);
        IReadOnlyList<LogColumn> columns = LoggingColumns();
        lease.SetLogging(controller, columns);
        controller.Start(columns);

        await viewModel.ReinitializeCommand.ExecuteAsync(null);
        Assert.Contains(log.Entries, e => !e.IsDebug && e.Message.Contains("Logging paused while the re-initialize uses the interface"));

        await lease.Resuming;    // the pause is undone (here it retries and, with no PCM that logs, gives up)
        Assert.False(lease.IsPaused);
        Assert.True(viewModel.IsConnected);    // the connection survived the re-initialize
    }

    [Fact]
    public async Task Disconnect_IsRefused_WhileAReadWriteOrVerifyHoldsTheBus()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        BusLease lease = QuickLease(log);
        VehicleViewModel viewModel = this.MakeViewModel(log, connection, lease);
        await viewModel.ChooseInterfaceCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsConnected);

        // A write is running: it holds the lease. Closing the interface under it can leave the PCM unusable.
        IDisposable write = await lease.AcquireAsync("write", mayChangePcm: true);
        await viewModel.DisconnectCommand.ExecuteAsync(null);

        Assert.True(connection.IsConnected);    // still open
        Assert.True(viewModel.IsConnected);
        Assert.Contains("A read, write or verify is using the interface", viewModel.Status);

        write.Dispose();    // the write is over: Disconnect works again
        await viewModel.DisconnectCommand.ExecuteAsync(null);
        Assert.False(connection.IsConnected);
    }

    [Fact]
    public async Task Disconnect_StopsLoggingFirst_SoTheRecordingClosesCleanly()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        BusLease lease = QuickLease(log);
        VehicleViewModel viewModel = this.MakeViewModel(log, connection, lease);
        await viewModel.ChooseInterfaceCommand.ExecuteAsync(null);

        LoggingController controller = new LoggingController(connection.Vehicle!, osid: 12221588, log);
        IReadOnlyList<LogColumn> columns = LoggingColumns();
        lease.SetLogging(controller, columns);
        controller.Start(columns);
        Assert.True(controller.IsRunning);

        await viewModel.DisconnectCommand.ExecuteAsync(null);

        Assert.False(controller.IsRunning);    // stopped by Disconnect, not left to die with the interface
        Assert.False(connection.IsConnected);
    }

    // Four PID columns: enough DPID groups to reach the PCM, which keeps the loop running long enough to pause.
    private static IReadOnlyList<LogColumn> LoggingColumns()
    {
        Conversion conversion = new Conversion("units", "x", "0.00");
        IEnumerable<LogColumn> Make(string id, uint pid) => new LogColumn[]
        {
            new LogColumn(
                new PidParameter(id, id, "A stand-in parameter.", "uint16", false, new[] { conversion }, pid, Array.Empty<uint>()),
                conversion,
                false),
        };

        return Make("TEST_A", 0x0100).Concat(Make("TEST_B", 0x0200)).Concat(Make("TEST_C", 0x0300)).Concat(Make("TEST_D", 0x0400)).ToList();
    }

    [Fact]
    public async Task Connect_TwiceDoesNothingTheSecondTime_BecauseItIsAlreadyConnected()
    {
        VehicleViewModel viewModel = await this.ConnectedViewModel();
        await viewModel.ConnectCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsConnected);
    }

    // ── Project ──────────────────────────────────────────────────────

    [Fact]
    public async Task CreateProject_MakesItOpensIt_AndClearsTheForm()
    {
        AppLog log = new AppLog();
        ProjectService projects = new ProjectService();
        VehicleViewModel viewModel = this.MakeViewModel(projects: projects);

        viewModel.NewProjectName = "Commodore VT";
        viewModel.NewProjectYear = "1998";
        viewModel.NewProjectMake = "Holden";
        viewModel.CreateProjectCommand.Execute(null);

        Assert.NotNull(projects.Project);
        Assert.Equal("Commodore VT", projects.Project!.DisplayName);
        Assert.Equal("Commodore VT", viewModel.CurrentProjectTitle);
        Assert.Equal("Project — Commodore VT", viewModel.ProjectHeaderText);
        Assert.Equal(string.Empty, viewModel.NewProjectName);    // the form is cleared
        Assert.False(viewModel.NewProjectExpanded);              // done with it until the next vehicle
        Assert.Contains(viewModel.Projects, p => p.DisplayName == "Commodore VT");
    }

    [Fact]
    public async Task CreateProject_WithoutAName_SaysSo_AndCreatesNothing()
    {
        AppLog log = new AppLog();
        ProjectService projects = new ProjectService();
        VehicleViewModel viewModel = this.MakeViewModel(projects: projects);

        viewModel.CreateProjectCommand.Execute(null);

        Assert.Null(projects.Project);
        Assert.True(viewModel.NewProjectExpanded);    // the form opened, to show where the name goes
        Assert.Contains("name", viewModel.Status);
        Assert.Empty(viewModel.Projects);
    }

    [Fact]
    public void OpenProject_OpensTheOneChosen_AndCloseProject_ClosesIt()
    {
        AppLog log = new AppLog();
        ProjectService projects = new ProjectService();
        VehicleViewModel viewModel = this.MakeViewModel(projects: projects);
        ProjectInfo project = projects.Create(new ProjectInfo { Name = "Commodore VT" });

        viewModel.OpenProjectCommand.Execute(project);
        Assert.Same(project, projects.Project);
        Assert.Equal("Commodore VT", viewModel.CurrentProjectTitle);
        Assert.Contains(viewModel.Projects, p => p.DisplayName == "Commodore VT");

        viewModel.CloseProjectCommand.Execute(null);
        Assert.Null(projects.Project);
        Assert.Equal("none", viewModel.CurrentProjectTitle);
    }

    [Fact]
    public async Task ChooseProjectsFolder_MovesTheFolder_TheViewOffersTheChooser()
    {
        AppLog log = new AppLog();
        VehicleViewModel viewModel = this.MakeViewModel();
        string chosen = Path.Combine(this.scratch, "elsewhere");
        viewModel.PickFolder = () => Task.FromResult<string?>(chosen);

        await viewModel.ChooseProjectsFolderCommand.ExecuteAsync(null);

        Assert.EndsWith("elsewhere", viewModel.ProjectsFolderText);
        Assert.Contains("Projects are now kept in", viewModel.Status);
    }

    [Fact]
    public async Task ChooseProjectsFolder_Cancelled_ChangesNothing()
    {
        AppLog log = new AppLog();
        VehicleViewModel viewModel = this.MakeViewModel();
        string before = viewModel.ProjectsFolderText;
        viewModel.PickFolder = () => Task.FromResult<string?>(null);

        await viewModel.ChooseProjectsFolderCommand.ExecuteAsync(null);

        Assert.Equal(before, viewModel.ProjectsFolderText);
    }

    // ── Editing the open project's details ───────────────────────────

    [Fact]
    public void OpeningTheEditForm_FillsItWithTheOpenProjectsDetails()
    {
        AppLog log = new AppLog();
        ProjectService projects = new ProjectService();
        VehicleViewModel viewModel = this.MakeViewModel(projects: projects);
        projects.Open(projects.Create(new ProjectInfo
        {
            Name = "Commodore VT",
            Year = "1998",
            Make = "Holden",
            Engine = "5.7 V8 LS1",
            Notes = "bench car",
        }));

        viewModel.EditDetailsExpanded = true;

        Assert.Equal("Commodore VT", viewModel.EditName);
        Assert.Equal("1998", viewModel.EditYear);
        Assert.Equal("Holden", viewModel.EditMake);
        Assert.Equal("5.7 V8 LS1", viewModel.EditEngine);
        Assert.Equal("bench car", viewModel.EditNotes);
    }

    [Fact]
    public async Task SaveProjectDetails_WritesTheEdits_AndTheTitleFollows()
    {
        AppLog log = new AppLog();
        ProjectService projects = new ProjectService();
        VehicleViewModel viewModel = this.MakeViewModel(projects: projects);
        ProjectInfo project = projects.Create(new ProjectInfo { Name = "Commodore VT" });
        projects.Open(project);

        viewModel.EditDetailsExpanded = true;
        viewModel.EditName = "My Impala P01";
        viewModel.EditYear = "1999";
        viewModel.EditMake = "Pontiac";
        viewModel.SaveProjectDetailsCommand.Execute(null);

        Assert.Equal("My Impala P01", projects.Project!.DisplayName);      // the open project was edited in place
        Assert.Equal("My Impala P01", viewModel.CurrentProjectTitle);      // the page followed
        Assert.Contains(viewModel.Projects, p => p.DisplayName == "My Impala P01");    // the list followed

        ProjectInfo reread = ProjectInfo.Load(project.ProjectFolder)!;     // and it reached project.json on disk
        Assert.Equal("My Impala P01", reread.Name);
        Assert.Equal("1999", reread.Year);
        Assert.Equal("Pontiac", reread.Make);
        Assert.Contains("saved", viewModel.Status);
    }

    [Fact]
    public void SaveProjectDetails_WithNoName_SaysSo_AndChangesNothing()
    {
        AppLog log = new AppLog();
        ProjectService projects = new ProjectService();
        VehicleViewModel viewModel = this.MakeViewModel(projects: projects);
        ProjectInfo project = projects.Create(new ProjectInfo { Name = "Commodore VT" });
        projects.Open(project);
        viewModel.EditName = "   ";

        viewModel.SaveProjectDetailsCommand.Execute(null);

        Assert.Equal("Commodore VT", projects.Project!.DisplayName);
        Assert.Contains("name", viewModel.Status);
    }

    [Fact]
    public void SaveProjectDetails_WithNoProjectOpen_SaysSo()
    {
        AppLog log = new AppLog();
        VehicleViewModel viewModel = this.MakeViewModel();

        viewModel.SaveProjectDetailsCommand.Execute(null);

        Assert.Contains("No project is open", viewModel.Status);
    }
}
