using PcmHacking;
using PcmSuite.App.Services;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The bus lease pauses logging while a read, write or verify has the interface, and starts it again afterwards - the
/// current suite's LoggerPause behaviour, on PCM Hammer's LoggingController. The mock PCM answers the interface but cannot
/// carry a logging session (it does not implement the DPID messages), so what these tests can show is: a running loop is
/// stopped, a resume retries while the PCM restarts and gives up when it never answers, and only one lease exists at a
/// time. A resume that succeeds is bench work, on hardware that logs.
/// </summary>
public class BusLeaseTests
{
    // Four real PID columns: three fill the first DPID group and the fourth opens a second, which is what gets past the
    // "add more parameters" check and sends the group configuration to the PCM. That negotiation takes the mock PCM a
    // fraction of a second to fail, which is the stand-in here for a session that is open and polling - long enough that
    // a pause taken straight after Start always finds the loop running.
    private static IReadOnlyList<LogColumn> Columns()
    {
        Conversion conversion = new Conversion("units", "x", "0.00");
        IEnumerable<LogColumn> Make(string id, uint pid) =>
            new LogColumn[]
            {
                new LogColumn(
                    new PidParameter(id, id, "A stand-in parameter.", "uint16", false, new[] { conversion }, pid, Array.Empty<uint>()),
                    conversion,
                    false),
            };

        return Make("TEST_A", 0x0100).Concat(Make("TEST_B", 0x0200)).Concat(Make("TEST_C", 0x0300)).Concat(Make("TEST_D", 0x0400)).ToList();
    }

    private static async Task<(AppLog Log, Vehicle Vehicle)> BuildVehicle()
    {
        AppLog log = new AppLog();
        MockDevice device = new MockDevice(new MockPort(log), log);
        Assert.True(await device.Initialize());

        Protocol protocol = new Protocol();
        ToolPresentNotifier notifier = new ToolPresentNotifier(device, protocol, log);
        Vehicle vehicle = new Vehicle(device, protocol, log, notifier, string.Empty);
        return (log, vehicle);
    }

    [Fact]
    public async Task Acquire_WithNothingLogging_TakesTheLeaseAtOnce_AndPausesNothing()
    {
        AppLog log = new AppLog();
        BusLease lease = new BusLease(log);

        using IDisposable held = await lease.AcquireAsync("read", mayChangePcm: false);

        Assert.False(lease.IsPaused);
        Assert.Same(Task.CompletedTask, lease.Resuming);    // no resume was started
        Assert.DoesNotContain(log.Entries, e => e.Message.StartsWith("Logging paused"));
    }

    [Fact]
    public async Task Acquire_PausesARunningLoggingLoop_ThenTheResumeRetriesAndGivesUp()
    {
        (AppLog log, Vehicle vehicle) = await BuildVehicle();
        LoggingController controller = new LoggingController(vehicle, osid: 12221588, log);
        IReadOnlyList<LogColumn> columns = Columns();
        BusLease lease = new BusLease(log) { Attempts = 2, RetryDelay = TimeSpan.FromMilliseconds(1) };
        lease.SetLogging(controller, columns);
        int toldToRebuild = 0;
        lease.PcmMayHaveChanged += _ => toldToRebuild++;

        controller.Start(columns);    // the loop is running: it works the PCM until its session opens or fails
        Assert.True(controller.IsRunning);

        IDisposable held = await lease.AcquireAsync("read", mayChangePcm: false);
        Assert.True(lease.IsPaused);
        Assert.False(controller.IsRunning);    // StopAsync waited for the loop to release the bus
        Assert.Contains(log.Entries, e => !e.IsDebug && e.Message.Contains("Logging paused while the read uses the interface"));

        held.Dispose();
        await lease.Resuming;    // the resume retries and, with no PCM that logs, gives up
        Assert.False(lease.IsPaused);
        Assert.False(controller.IsRunning);
        Assert.Contains(log.Entries, e => !e.IsDebug && e.Message.Contains("Waiting for the PCM to answer"));
        Assert.Contains(log.Entries, e => !e.IsDebug && e.Message.StartsWith("Logging could not resume"));
        Assert.Equal(0, toldToRebuild);    // a read resumes logging; the page is not told to rebuild
    }

    [Fact]
    public async Task Acquire_SecondCallerWaitsUntilTheFirstLeaseIsDisposed()
    {
        AppLog log = new AppLog();
        BusLease lease = new BusLease(log);

        IDisposable held = await lease.AcquireAsync("read", mayChangePcm: false);

        Task<IDisposable> waiting = lease.AcquireAsync("write", mayChangePcm: true);
        await Task.Delay(200);
        Assert.False(waiting.IsCompleted);    // one talker: the second caller has not got in yet

        held.Dispose();
        using IDisposable second = await waiting;
        Assert.True(waiting.IsCompleted);
    }

    [Fact]
    public async Task Acquire_ForAWrite_DoesNotResumeTheOldLogging_ThePageMustRebuild()
    {
        (AppLog log, Vehicle vehicle) = await BuildVehicle();
        LoggingController controller = new LoggingController(vehicle, osid: 12221588, log);
        IReadOnlyList<LogColumn> columns = Columns();
        BusLease lease = new BusLease(log);
        lease.SetLogging(controller, columns);
        bool? toldWasLogging = null;
        int told = 0;
        lease.PcmMayHaveChanged += wasLogging => { told++; toldWasLogging = wasLogging; };

        controller.Start(columns);
        IDisposable held = await lease.AcquireAsync("write", mayChangePcm: true);
        Assert.True(lease.IsPaused);
        Assert.False(controller.IsRunning);

        held.Dispose();
        Assert.Same(Task.CompletedTask, lease.Resuming);    // no resume was started
        Assert.False(lease.IsPaused);
        Assert.False(controller.IsRunning);                 // ...so nothing was restarted either
        Assert.Equal(1, told);
        Assert.True(toldWasLogging);                        // the page is told it was logging: start again after rebuilding
        Assert.DoesNotContain(log.Entries, e => e.Message.Contains("Waiting for the PCM to answer"));
        Assert.DoesNotContain(log.Entries, e => e.Message.StartsWith("Logging could not resume"));
    }

    [Fact]
    public async Task Acquire_ForAWrite_WithNothingLogging_StillTellsThePageToRebuild()
    {
        (AppLog log, Vehicle vehicle) = await BuildVehicle();
        LoggingController controller = new LoggingController(vehicle, osid: 12221588, log);
        BusLease lease = new BusLease(log);
        lease.SetLogging(controller, Columns());            // built, but not started: nothing to pause
        bool? toldWasLogging = null;
        lease.PcmMayHaveChanged += wasLogging => toldWasLogging = wasLogging;

        using IDisposable held = await lease.AcquireAsync("write", mayChangePcm: true);
        Assert.False(lease.IsPaused);

        held.Dispose();
        Assert.Same(Task.CompletedTask, lease.Resuming);
        Assert.False(controller.IsRunning);                 // nothing was started behind the page's back
        Assert.False(toldWasLogging);                       // the parameters may be stale all the same
    }

    [Fact]
    public async Task Forget_StopsTheResumeAndForgetsWhatWasPaused()
    {
        (AppLog log, Vehicle vehicle) = await BuildVehicle();
        LoggingController controller = new LoggingController(vehicle, osid: 12221588, log);
        IReadOnlyList<LogColumn> columns = Columns();
        BusLease lease = new BusLease(log) { Attempts = 2, RetryDelay = TimeSpan.FromMilliseconds(1) };
        lease.SetLogging(controller, columns);

        controller.Start(columns);
        IDisposable held = await lease.AcquireAsync("read", mayChangePcm: false);
        Assert.True(lease.IsPaused);

        await lease.ForgetAsync();    // the interface is going away
        Assert.False(lease.IsPaused);

        held.Dispose();               // so disposing the lease starts no resume
        Assert.Same(Task.CompletedTask, lease.Resuming);
        Assert.DoesNotContain(log.Entries, e => e.Message.Contains("Waiting for the PCM to answer"));
    }

    [Fact]
    public async Task IsHeld_IsTrueExactlyWhileALeaseIsHeld()
    {
        BusLease lease = new BusLease(new AppLog());
        Assert.False(lease.IsHeld);

        IDisposable held = await lease.AcquireAsync("write", mayChangePcm: true);
        Assert.True(lease.IsHeld);    // Disconnect and closing the window refuse while this is true

        held.Dispose();
        Assert.False(lease.IsHeld);
    }

    [Fact]
    public async Task StopLogging_StopsTheRunningLoop_AndForgetsWhatWasPaused()
    {
        (AppLog log, Vehicle vehicle) = await BuildVehicle();
        LoggingController controller = new LoggingController(vehicle, osid: 12221588, log);
        IReadOnlyList<LogColumn> columns = Columns();
        BusLease lease = new BusLease(log) { Attempts = 2, RetryDelay = TimeSpan.FromMilliseconds(1) };
        lease.SetLogging(controller, columns);

        controller.Start(columns);
        Assert.True(controller.IsRunning);

        await lease.StopLoggingAsync();    // what Disconnect and closing the window do first

        Assert.False(controller.IsRunning);
        Assert.False(lease.IsPaused);
    }
}
