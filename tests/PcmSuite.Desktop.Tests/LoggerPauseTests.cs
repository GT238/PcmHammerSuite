using PcmHacking;
using Xunit;
using FlashViewModel = PCMHammerAvalonia.ViewModels.MainWindowViewModel;
using LoggerViewModel = PCMLoggerAvalonia.ViewModels.MainWindowViewModel;

namespace PcmSuite.Desktop.Tests;

/// <summary>
/// The Logger keeps the shared interface until Flash actually talks to the PCM: Flash calls its host around every such
/// operation, and the suite pauses the Logger before and reconnects it (with the same parameters) after. PCM Hammer's
/// MockDevice stands in for the interface and answers as a PCM.
/// </summary>
public class LoggerPauseTests
{
    // PCM Hammer's view models post to Avalonia's UI thread: make sure the headless session owns it first.
    public LoggerPauseTests() => _ = HeadlessUi.Session;

    private sealed class QuietLogger : ILogger
    {
        public void AddUserMessage(string message) { }
        public void AddDebugMessage(string message) { }
        public void StatusUpdateActivity(string activity) { }
        public void StatusUpdateTimeRemaining(string remaining) { }
        public void StatusUpdatePercentDone(string percent) { }
        public void StatusUpdateRetryCount(string retries) { }
        public void StatusUpdateProgressBar(double completed, bool visible) { }
        public void StatusUpdateKbps(string kbps) { }
        public void StatusUpdateReset() { }
        public void StatusUpdateReset(string unused) { }
    }

    private static async Task<Device> OpenDevice()
    {
        QuietLogger log = new();
        MockDevice device = new(new MockPort(log), log);
        Assert.True(await device.Initialize());
        return device;
    }

    private static async Task<LoggerViewModel> ConnectedLogger(Device device)
    {
        LoggerViewModel logger = new() { IsHostManaged = true, HostDevice = () => Task.FromResult<(Device, bool)?>((device, false)) };
        await logger.ConnectCommand.ExecuteAsync(null);
        Assert.True(logger.IsConnected, logger.StatusText);
        return logger;
    }

    [Fact]
    public async Task Pause_DisconnectsTheLogger_AndResume_ReconnectsItWithTheSameParameters()
    {
        Device device = await OpenDevice();
        LoggerViewModel logger = await ConnectedLogger(device);
        Assert.NotEmpty(logger.ParameterRows);

        // The user's own choice: exactly one parameter ticked.
        foreach (var row in logger.ParameterRows)
        {
            row.Enabled = false;
        }

        string chosen = logger.ParameterRows.Last().Id;
        logger.ParameterRows.Last().Enabled = true;

        List<string> reports = new();
        LoggerPause pause = new(logger, reports.Add) { RetryDelay = TimeSpan.FromMilliseconds(10) };

        Assert.True(await pause.PauseAsync());
        Assert.False(logger.IsConnected);
        Assert.True(pause.IsPaused);

        await pause.ResumeAsync();
        await pause.Resuming;

        Assert.True(logger.IsConnected, logger.StatusText);
        Assert.False(pause.IsPaused);
        Assert.Equal(new[] { chosen }, logger.ParameterRows.Where(r => r.Enabled).Select(r => r.Id));
        Assert.Contains("Logger reconnected.", reports);
    }

    [Fact]
    public async Task Pause_WithTheLoggerNotConnected_DoesNothing_AndResumeDoesNotConnectIt()
    {
        LoggerViewModel logger = new() { IsHostManaged = true };
        LoggerPause pause = new(logger, _ => { });

        Assert.True(await pause.PauseAsync());
        await pause.ResumeAsync();
        await pause.Resuming;

        Assert.False(pause.IsPaused);
        Assert.False(logger.IsConnected);
    }

    [Fact]
    public async Task Resume_KeepsTrying_ThenGivesUp_WhenThePcmDoesNotAnswer()
    {
        Device device = await OpenDevice();
        bool interfaceThere = true;
        LoggerViewModel logger = new()
        {
            IsHostManaged = true,
            HostDevice = () => Task.FromResult<(Device, bool)?>(interfaceThere ? (device, false) : null),
        };
        await logger.ConnectCommand.ExecuteAsync(null);
        Assert.True(logger.IsConnected);

        List<string> reports = new();
        LoggerPause pause = new(logger, reports.Add) { Attempts = 3, RetryDelay = TimeSpan.FromMilliseconds(10) };
        await pause.PauseAsync();
        interfaceThere = false;    // nothing to reconnect to

        await pause.ResumeAsync();
        await pause.Resuming;

        Assert.False(logger.IsConnected);
        Assert.False(pause.IsPaused);
        Assert.Contains(reports, r => r.StartsWith("Waiting for the PCM"));
        Assert.Contains(reports, r => r.StartsWith("The Logger could not reconnect"));
    }

    [Fact]
    public async Task Flash_CallsTheHostAroundAnOperationThatUsesThePcm()
    {
        Device device = await OpenDevice();
        FlashViewModel flash = new() { HostDevice = () => Task.FromResult<(Device, bool)?>((device, false)) };
        await flash.SelectDeviceCommand.ExecuteAsync(null);

        List<string> calls = new();
        flash.BeforeBusUse = () =>
        {
            calls.Add("before");
            return Task.FromResult(true);
        };
        flash.AfterBusUse = () =>
        {
            calls.Add("after");
            return Task.CompletedTask;
        };

        await flash.ReadPropertiesCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "before", "after" }, calls);
    }

    [Fact]
    public async Task Flash_DoesNotRunTheOperation_WhenTheHostSaysNo()
    {
        Device device = await OpenDevice();
        FlashViewModel flash = new() { HostDevice = () => Task.FromResult<(Device, bool)?>((device, false)) };
        await flash.SelectDeviceCommand.ExecuteAsync(null);

        bool after = false;
        bool ran = false;
        flash.BeforeBusUse = () => Task.FromResult(false);
        flash.AfterBusUse = () =>
        {
            after = true;
            return Task.CompletedTask;
        };
        flash.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FlashViewModel.IsOperationRunning) && flash.IsOperationRunning)
            {
                ran = true;
            }
        };

        await flash.ReadPropertiesCommand.ExecuteAsync(null);

        Assert.False(ran);
        Assert.False(after);
    }

    [Fact]
    public async Task Flash_DoesNotCallTheHost_ForAFileCheck()
    {
        // Test File Checksums reads a file, not the PCM: the Logger has no reason to pause.
        string bin = Path.Combine(AppContext.BaseDirectory, "TestData", "P01_512KiB_12221588.bin");
        int calls = 0;
        FlashViewModel flash = new()
        {
            PreselectedBinPath = bin,
            BeforeBusUse = () =>
            {
                calls++;
                return Task.FromResult(true);
            },
        };

        await flash.TestFileChecksumsCommand.ExecuteAsync(null);

        Assert.Equal(0, calls);
    }
}
