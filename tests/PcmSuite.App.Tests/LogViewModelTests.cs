using PcmHacking;
using PcmSuite.App.Pages.Log;
using PcmSuite.App.Services;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The Log page's view model: identify the mock PCM, list its parameters, tick and un-tick them, apply profiles, and
/// answer trouble-code reads over the borrowed bus. The mock answers the identity query, but it does not implement the
/// DPID messages a logging session needs, so "start logging against the mock" tests the graceful failure path - a real
/// logging session is bench work.
/// </summary>
[Collection("scratch folders")]
public class LogViewModelTests : IDisposable
{
    private readonly string scratch;
    private readonly string? oldData;
    private readonly string? oldDocs;

    public LogViewModelTests()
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

    internal static async Task<(AppLog Log, LogViewModel ViewModel)> ConnectedAndPrepared(ProjectService? projects = null)
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        Assert.True(await connection.ConnectAsync(MockSelection()));

        projects ??= new ProjectService();
        projects.Open(projects.Create(new ProjectInfo { Name = "Commodore VT" }));

        LogViewModel viewModel = new LogViewModel(log, connection, new BusLease(log), projects);

        // Connecting auto-prepares in the background; wait for that to finish (or run it if it has not started).
        for (int attempt = 0; attempt < 100 && viewModel.Busy; attempt++)
        {
            await Task.Delay(50);
        }

        if (!viewModel.IsPrepared)
        {
            await viewModel.PrepareCommand.ExecuteAsync(null);
        }

        Assert.True(viewModel.IsPrepared, viewModel.Status);
        return (log, viewModel);
    }

    [Fact]
    public async Task Prepare_UsesTheOperatingSystemTheAppAlreadyKnows_WithoutAskingAgain()
    {
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService projects) = MakeServices();
        Assert.True(await connection.ConnectAsync(MockSelection()));

        // The Vehicle page's connect read a P01: the app knows the operating system (a value that is NOT what the mock
        // answers when asked, so using it proves no second query happened).
        connection.NoteOperatingSystemId(12212156);

        LogViewModel viewModel = new LogViewModel(log, connection, lease, projects);
        await viewModel.PrepareCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsPrepared, viewModel.Status);
        Assert.Contains("12212156", viewModel.OsidText);
        Assert.NotEmpty(viewModel.ParameterRows);
    }

    [Fact]
    public async Task Connecting_TriggersThePrepare_ByItself()
    {
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService projects) = MakeServices();
        LogViewModel viewModel = new LogViewModel(log, connection, lease, projects);
        Assert.False(viewModel.IsPrepared);

        projects.Open(projects.Create(new ProjectInfo { Name = "Commodore VT" }));
        Assert.True(await connection.ConnectAsync(MockSelection()));

        // Connecting (on the Vehicle page) kicked the Log page's prepare off by itself. It runs in the background;
        // wait for it, then note the identity the Vehicle page would have filled in meanwhile.
        await Task.Delay(300);
        connection.NoteOperatingSystemId(12593358);
        if (!viewModel.IsPrepared)
        {
            await Task.Delay(500);
            Assert.True(viewModel.IsPrepared, viewModel.Status);
        }
    }

    [Fact]
    public async Task Prepare_WithNothingKnown_AsksThePcm_AndListsItsParameters()
    {
        (AppLog _, LogViewModel viewModel) = await LogViewModelTests.ConnectedAndPrepared();

        Assert.True(viewModel.IsPrepared, viewModel.Status);
        Assert.Contains("12593358", viewModel.OsidText);    // what the mock PCM answers
        Assert.NotEmpty(viewModel.ParameterRows);
        Assert.Contains(viewModel.Profiles, profile => profile.Name == "Overview");    // seeded from the bundled files
        Assert.Equal(viewModel.Profiles.Count, viewModel.Profiles.Select(p => p.Name).Distinct().Count());
        Assert.False(viewModel.PrepareReady);               // already prepared
        Assert.Contains("parameters", viewModel.Status);
    }

    [Fact]
    public void EnablingRows_BuildsColumns_InTheChosenUnits()
    {
        (AppLog log, LogViewModel viewModel) = LogViewModelTests.ConnectedAndPrepared().Result;

        foreach (ParameterRow row in viewModel.ParameterRows)
        {
            row.Enabled = false;
        }

        Assert.Empty(viewModel.BuildColumns());

        ParameterRow first = viewModel.ParameterRows.First();
        first.Enabled = true;
        first.SelectedUnit = first.UnitOptions.Last();
        first.Zoom = true;

        List<LogColumn> columns = viewModel.BuildColumns();
        Assert.Single(columns);
        Assert.Equal(first.Id, columns[0].Parameter.Id);
        Assert.Equal(first.UnitOptions.Last(), columns[0].Conversion.Units);
        Assert.True(columns[0].Zoom);    // zoom marks the row for the chart
    }

    [Fact]
    public async Task Start_WithNoParametersTicked_SaysSo_AndLogsNothing()
    {
        (AppLog _, LogViewModel viewModel) = await LogViewModelTests.ConnectedAndPrepared();

        // Connecting auto-applies the default profile, which ticks rows: un-tick everything to reach the guard.
        foreach (ParameterRow row in viewModel.ParameterRows)
        {
            row.Enabled = false;
        }

        viewModel.StartCommand.Execute(null);

        Assert.False(viewModel.IsLogging);
        Assert.Contains("Tick some parameters", viewModel.Status);
    }

    [Fact]
    public async Task Start_AgainstAPcmThatCannotCarryASession_FailsGracefully_AndUnregistersTheLease()
    {
        (AppLog log, LogViewModel viewModel) = await LogViewModelTests.ConnectedAndPrepared();
        foreach (ParameterRow row in viewModel.ParameterRows.Take(3))
        {
            row.Enabled = true;
        }

        viewModel.StartCommand.Execute(null);
        Assert.True(viewModel.IsLogging);    // the loop starts, and works the PCM for its session

        await Task.Delay(500);    // the mock cannot open a logging session: the loop fails almost at once
        Assert.False(viewModel.IsLogging);
        Assert.Contains("Logging failed", viewModel.Status);
    }

    [Fact]
    public async Task Start_RegistersTheLoggingWithTheBusLease_AndFailingUnregistersIt()
    {
        // Four ticked columns reach the PCM's parameter configuration, which takes the mock long enough to fail that
        // the registration (done synchronously inside Start) is observable before the loop dies.
        (AppLog log, ConnectionService connection, BusLease lease, ProjectService projects) = MakeServices();
        Assert.True(await connection.ConnectAsync(MockSelection()));
        projects.Open(projects.Create(new ProjectInfo { Name = "Commodore VT" }));
        LogViewModel viewModel = new LogViewModel(log, connection, lease, projects);
        await viewModel.PrepareCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsPrepared);

        var rows = viewModel.ParameterRows;
        foreach (ParameterRow row in new[] { rows[0], rows[1], rows[2], rows[3] })
        {
            row.Enabled = true;
        }

        viewModel.StartCommand.Execute(null);
        Assert.True(viewModel.IsLogging);
        Assert.True(lease.HasRegisteredLogging);    // a read or write elsewhere will pause this loop

        await Task.Delay(2000);    // the mock cannot carry the session: the loop fails and lets the registration go
        Assert.False(viewModel.IsLogging);
        Assert.False(lease.HasRegisteredLogging);
    }

    [Fact]
    public async Task TheFilter_ShowsOnlyTheMatchingParameters()
    {
        (AppLog _, LogViewModel viewModel) = await LogViewModelTests.ConnectedAndPrepared();
        Assert.NotEmpty(viewModel.VisibleRows);

        viewModel.FilterText = "ECT";

        Assert.NotEmpty(viewModel.VisibleRows);
        Assert.All(viewModel.VisibleRows, row =>
            Assert.True(row.Name.Contains("ECT", StringComparison.OrdinalIgnoreCase) ||
                        row.Id.Contains("ECT", StringComparison.OrdinalIgnoreCase),
                        "'" + row.Name + "' does not match the filter"));

        viewModel.FilterText = string.Empty;
        Assert.Equal(viewModel.ParameterRows.Count, viewModel.VisibleRows.Count);
    }

    [Fact]
    public async Task ApplyProfile_TicksTheProfiledRows()
    {
        (AppLog _, LogViewModel viewModel) = await LogViewModelTests.ConnectedAndPrepared();

        LogProfileInfo? profile = viewModel.Profiles.FirstOrDefault();
        if (profile == null)
        {
            return;    // nothing seeded: the seeding contract is covered by the Prepare test
        }

        viewModel.SelectedProfile = profile;
        viewModel.ApplyProfileCommand.Execute(null);

        Assert.Contains("applied", viewModel.Status);
        if (viewModel.Status.Contains("Could not read", StringComparison.OrdinalIgnoreCase))
        {
            return;    // the profile ticked nothing this OS supports; the guard message says so
        }

        Assert.NotEmpty(viewModel.BuildColumns());
    }

    [Fact]
    public async Task ApplyingAProfile_ReplacesWhatTheDefaultHadTicked()
    {
        (AppLog _, LogViewModel viewModel) = await LogViewModelTests.ConnectedAndPrepared();

        // Prepare ticks the default Overview profile: more than eight parameters.
        Assert.True(viewModel.BuildColumns().Count > 8, "the default profile did not tick anything");

        LogProfileInfo fuelTrims = viewModel.Profiles.Single(profile => profile.Name == "Fuel Trims");
        viewModel.SelectedProfile = fuelTrims;
        viewModel.ApplyProfileCommand.Execute(null);

        // A profile is a set: exactly its eight parameters are left ticked, not the default's plus its own.
        List<LogColumn> columns = viewModel.BuildColumns();
        Assert.Equal(8, columns.Count);
        Assert.Equal(8, viewModel.ParameterRows.Count(row => row.Enabled));
        Assert.Equal(8, viewModel.LiveRows.Count);    // the Live values pane follows the ticked set
        Assert.Equal(8, viewModel.ChartedSeries.Count);    // every ticked parameter is traced (the profiles' zoom flag is not a chart filter)
        Assert.Equal(8, viewModel.VisibleSeries.Count);    // and the legend lists the drawn traces, five per column
        Assert.Contains(viewModel.ChartedSeries, one => one.Name == "Engine Speed");
        Assert.Contains(columns, column => column.Parameter.Id == "EngineSpeed");
        Assert.Contains(columns, column => column.Parameter.Id == "ShortTermFTLeftBank");

        // Ticking one more, by hand, puts it in the pane too.
        ParameterRow extra = viewModel.ParameterRows.First(row => !row.Enabled);
        extra.Enabled = true;
        Assert.Contains(extra, viewModel.LiveRows);
    }

    [Fact]
    public async Task TheChart_IsNotControlledByTheZoomFlag()
    {
        (AppLog _, LogViewModel viewModel) = await LogViewModelTests.ConnectedAndPrepared();

        foreach (ParameterRow row in viewModel.ParameterRows)
        {
            row.Enabled = false;
        }

        Assert.Empty(viewModel.ChartedSeries);

        // Tick one with its zoom marker off: it is traced anyway.
        ParameterRow traced = viewModel.ParameterRows[0];
        traced.Zoom = false;
        traced.Enabled = true;

        ChartSeries series = Assert.Single(viewModel.ChartedSeries);
        Assert.Equal(traced.Name, series.Name);
    }

    [Fact]
    public async Task HidingATrace_OnlyChangesTheDrawing_AndSurvivesARebuild()
    {
        (AppLog _, LogViewModel viewModel) = await LogViewModelTests.ConnectedAndPrepared();

        ChartSeries first = viewModel.ChartedSeries[0];
        string id = first.ParameterId;

        // The chart's menu calls this when a trace is hidden.
        viewModel.SetTraceVisible(id, false);
        Assert.False(first.Visible);
        Assert.DoesNotContain(first, viewModel.VisibleSeries);    // the legend lists only the drawn traces

        // It is still ticked, still in the live values, and still in the columns sent to the logger: only the drawing changed.
        Assert.True(viewModel.ParameterRows.Single(row => row.Id == id).Enabled);
        Assert.Contains(viewModel.LiveRows, row => row.Id == id);
        Assert.Contains(viewModel.BuildColumns(), column => column.Parameter.Id == id);

        // Ticking another parameter rebuilds the chart; the hidden trace stays hidden rather than reappearing.
        ParameterRow other = viewModel.ParameterRows.First(row => row.Id != id);
        other.Enabled = !other.Enabled;

        Assert.False(viewModel.ChartedSeries.Single(one => one.ParameterId == id).Visible);
        Assert.DoesNotContain(viewModel.VisibleSeries, one => one.ParameterId == id);
        Assert.All(
            viewModel.ChartedSeries.Where(one => one.ParameterId != id),
            one => Assert.True(one.Visible));

        // And the menu can show it again.
        viewModel.SetTraceVisible(id, true);
        Assert.True(viewModel.ChartedSeries.Single(one => one.ParameterId == id).Visible);
        Assert.Contains(viewModel.VisibleSeries, one => one.ParameterId == id);
    }

    // ── After a write the PCM restarts: the page waits for it, and does not give up on the first silence ──

    private static async Task<(ConnectionService Connection, BusLease Lease, LogViewModel ViewModel)> PreparedWithLease()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        Assert.True(await connection.ConnectAsync(MockSelection()));
        ProjectService projects = new ProjectService();
        projects.Open(projects.Create(new ProjectInfo { Name = "Commodore VT" }));

        BusLease lease = new BusLease(log);
        LogViewModel viewModel = new LogViewModel(log, connection, lease, projects)
        {
            RebuildRetryDelay = TimeSpan.FromMilliseconds(20),
        };
        for (int attempt = 0; attempt < 100 && viewModel.Busy; attempt++)
        {
            await Task.Delay(50);
        }

        if (!viewModel.IsPrepared)
        {
            await viewModel.PrepareCommand.ExecuteAsync(null);
        }

        Assert.True(viewModel.IsPrepared, viewModel.Status);
        return (connection, lease, viewModel);
    }

    private static async Task<bool> Eventually(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(25);
        }

        return condition();
    }

    [Fact]
    public async Task AfterAWrite_ThePageKeepsAsking_WhileThePcmRestarts_ThenRebuilds()
    {
        (ConnectionService connection, BusLease lease, LogViewModel viewModel) = await PreparedWithLease();
        int asked = 0;
        viewModel.AskForOperatingSystemAfterWrite = () =>
        {
            asked++;
            return Task.FromResult<uint?>(asked < 3 ? null : 12212156u);    // silent twice, then the restarted PCM answers
        };

        (await lease.AcquireAsync("write", mayChangePcm: true)).Dispose();    // the write ends

        Assert.True(await Eventually(() => viewModel.OsidText.Contains("12212156")), viewModel.Status);
        Assert.Equal(3, asked);
        Assert.Contains("Rebuilt the parameter list after the write", viewModel.Status);
    }

    [Fact]
    public async Task AfterAWrite_ThePageGivesUp_WithAMessage_WhenThePcmNeverAnswers()
    {
        (ConnectionService connection, BusLease lease, LogViewModel viewModel) = await PreparedWithLease();
        viewModel.RebuildAttempts = 3;
        int asked = 0;
        viewModel.AskForOperatingSystemAfterWrite = () =>
        {
            asked++;
            return Task.FromResult<uint?>(null);
        };

        (await lease.AcquireAsync("write", mayChangePcm: true)).Dispose();

        Assert.True(await Eventually(() => viewModel.Status.Contains("did not answer after the write")), viewModel.Status);
        Assert.Equal(3, asked);    // asked, waited, asked, waited, asked: then it stopped
    }

    [Fact]
    public async Task AfterAWrite_ThePageStopsAsking_IfTheInterfaceIsClosedMeanwhile()
    {
        (ConnectionService connection, BusLease lease, LogViewModel viewModel) = await PreparedWithLease();
        int asked = 0;
        viewModel.AskForOperatingSystemAfterWrite = () =>
        {
            asked++;
            connection.Disconnect();    // the person disconnects while the page is waiting
            return Task.FromResult<uint?>(null);
        };

        (await lease.AcquireAsync("write", mayChangePcm: true)).Dispose();

        await Task.Delay(400);    // many retry delays: it must not have asked again on a closed interface
        Assert.Equal(1, asked);
    }
}
