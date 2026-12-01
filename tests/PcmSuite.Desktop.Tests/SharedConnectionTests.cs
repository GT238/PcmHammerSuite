using PcmHacking;
using Xunit;
using FlashViewModel = PCMHammerAvalonia.ViewModels.MainWindowViewModel;
using LoggerViewModel = PCMLoggerAvalonia.ViewModels.MainWindowViewModel;

namespace PcmSuite.Desktop.Tests;

/// <summary>
/// The suite opens one interface and hands it to PCM Hammer's Flash and Logger screens through their HostDevice hooks. The rule
/// that matters: a screen uses the suite's interface and lets it go, but never closes it, because the other screen and the suite
/// still need it. PCM Hammer's MockDevice stands in for the interface and counts whether it was closed.
/// </summary>
public class SharedConnectionTests
{
    // PCM Hammer's view models post to Avalonia's UI thread: make sure the headless session owns it first.
    public SharedConnectionTests() => _ = HeadlessUi.Session;

    /// <summary>PCM Hammer's mock interface, counting how often it is closed.</summary>
    private sealed class CountingDevice(ILogger logger) : MockDevice(new MockPort(logger), logger)
    {
        public int Closed { get; private set; }

        protected override void Dispose(bool disposing) => this.Closed++;
    }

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

    private static async Task<CountingDevice> OpenDevice()
    {
        CountingDevice device = new(new QuietLogger());
        Assert.True(await device.Initialize());
        return device;
    }

    [Fact]
    public async Task Flash_TakesTheHostsInterface_AndLetsItGoWithoutClosingIt()
    {
        CountingDevice device = await OpenDevice();
        FlashViewModel flash = new() { HostDevice = () => Task.FromResult<(Device, bool)?>((device, true)) };

        await flash.SelectDeviceCommand.ExecuteAsync(null);

        Assert.Same(device, flash.SelectedDevice);
        Assert.NotNull(flash.Vehicle);
        Assert.True(flash.Vehicle!.Enable4xReadWrite);    // the host's 4x setting
        Assert.NotNull(flash.PcmReader);
        Assert.NotNull(flash.PcmFlasher);

        Assert.True(flash.ReleaseDevice());

        Assert.Null(flash.SelectedDevice);
        Assert.Null(flash.Vehicle);
        Assert.Equal(0, device.Closed);
    }

    [Fact]
    public async Task Flash_WithNoInterfaceConnected_SaysSo_AndHoldsNothing()
    {
        FlashViewModel flash = new() { HostDevice = () => Task.FromResult<(Device, bool)?>(null) };

        await flash.SelectDeviceCommand.ExecuteAsync(null);

        Assert.Null(flash.SelectedDevice);
        Assert.Contains("No interface is connected", flash.StatusText);
    }

    [Fact]
    public async Task Flash_ReleasesItsOwnInterfaceByClosingIt_AsBefore()
    {
        // Without the hook (PCM Hammer on its own) the flasher owns its interface, so releasing it closes it.
        CountingDevice device = await OpenDevice();
        FlashViewModel flash = new() { SelectedDevice = device };

        Assert.True(flash.ReleaseDevice());

        Assert.Equal(1, device.Closed);
    }

    [Fact]
    public async Task Logger_TakesTheHostsInterface_AndLetsItGoWithoutClosingIt()
    {
        CountingDevice device = await OpenDevice();
        LoggerViewModel logger = new() { HostDevice = () => Task.FromResult<(Device, bool)?>((device, false)) };

        // PCM Hammer's mock port answers as a PCM, so the Logger connects through the host's interface.
        await logger.ConnectCommand.ExecuteAsync(null);
        Assert.True(logger.IsConnected, logger.StatusText);

        await logger.ToggleConnectionCommand.ExecuteAsync(null);    // Disconnect

        Assert.False(logger.IsConnected);
        Assert.Equal(0, device.Closed);
    }

    [Fact]
    public async Task Logger_WithNoInterfaceConnected_SaysSo()
    {
        LoggerViewModel logger = new() { HostDevice = () => Task.FromResult<(Device, bool)?>(null) };

        await logger.ConnectCommand.ExecuteAsync(null);

        Assert.False(logger.IsConnected);
        Assert.Contains("No interface is connected", logger.StatusText);
    }

    [Fact]
    public async Task Flash_UsesTheFileTheHostChose_Once_InsteadOfThePicker()
    {
        string bin = Path.Combine(AppContext.BaseDirectory, "TestData", "P01_512KiB_12221588.bin");
        FlashViewModel flash = new() { PreselectedBinPath = bin };
        List<string> statuses = new();
        flash.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FlashViewModel.StatusText))
            {
                statuses.Add(flash.StatusText);
            }
        };

        await flash.TestFileChecksumsCommand.ExecuteAsync(null);

        // The file was validated without a file picker (with no window there is no picker: it would have stopped at once).
        Assert.Contains("Validation Complete.", statuses);
        Assert.Null(flash.PreselectedBinPath);    // used once
    }

    [Fact]
    public void Flash_HostBinFolder_IsWhereItsFilePickerStarts()
    {
        string folder = Path.GetTempPath();
        FlashViewModel flash = new() { HostBinFolder = folder, HostReadsFolder = Path.Combine(folder, "reads") };

        Assert.Equal(folder, flash.HostBinFolder);
        Assert.EndsWith("reads", flash.HostReadsFolder);
    }
}
