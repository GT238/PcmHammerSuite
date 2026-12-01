using PcmHacking;
using PcmSuite.App.Services;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The connection service owns the one Device and the Vehicle built on it. PCM Hammer's MockDevice stands in for the
/// interface, reached the same way the app reaches real hardware: through DeviceFactory with a DeviceSelection naming the
/// mock port. The tests of the initialize limit come in through OpenDeviceAsync instead, because that is where a device
/// built by hand - one that never answers - can be tried. The saving of a choice to settings is not tested here: it writes
/// the per-user configuration, which tests must not fill with mock devices.
/// </summary>
public class ConnectionServiceTests
{
    private static DeviceSelection MockSelection() => new DeviceSelection(
        DeviceConfiguration.Constants.DeviceCategorySerial, string.Empty, MockPort.PortName, MockDevice.DeviceType);

    [Fact]
    public async Task Connect_BuildsTheDeviceAndVehicle_AndDebugMessagesReachTheAppLog()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        bool changed = false;
        connection.Changed += () => changed = true;
        connection.Enable4x = false;

        Assert.True(await connection.ConnectAsync(MockSelection()));

        Assert.True(connection.IsConnected);
        Assert.IsType<MockDevice>(connection.Device);
        Assert.NotNull(connection.Vehicle);
        Assert.False(connection.Vehicle!.Enable4xReadWrite);
        Assert.Equal("Mock device", connection.Description);
        Assert.True(changed);

        // The rule the current suite breaks: the interface's own messages, debug ones included, land in the app log.
        Assert.Contains(log.Entries, e => e.IsDebug && e.Message.Contains("Vehicle pipeline established"));
        Assert.Contains(log.Entries, e => !e.IsDebug && e.Message.StartsWith("Connected to Mock Serial Device on Mock Port"));
    }

    [Fact]
    public async Task TheOperatingSystem_NotedOnce_SurvivesUntilTheInterfaceCloses()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        Assert.True(await connection.ConnectAsync(MockSelection()));
        Assert.Null(connection.OperatingSystemId);    // a connection is not a PCM yet

        connection.NoteOperatingSystemId(12212156);
        Assert.Equal((uint?)12212156, connection.OperatingSystemId);

        connection.Disconnect();
        Assert.Null(connection.OperatingSystemId);    // the next connection is a different PCM until it says otherwise
    }

    [Fact]
    public async Task Connect_WithNothingUsable_FailsAndLeavesTheConnectionClosed()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);

        Assert.False(await connection.ConnectAsync(DeviceSelection.None));

        Assert.False(connection.IsConnected);
        Assert.Null(connection.Vehicle);
        Assert.Equal("Not connected", connection.Description);
        Assert.Contains(log.Entries, e => !e.IsDebug && e.Message.StartsWith("Unable to open"));
    }

    [Fact]
    public async Task Connect_WhileAlreadyConnected_ReplacesTheConnection()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);

        Assert.True(await connection.ConnectAsync(MockSelection()));
        Device first = connection.Device!;
        Assert.True(await connection.ConnectAsync(MockSelection()));

        Assert.True(connection.IsConnected);
        Assert.NotSame(first, connection.Device);
    }

    [Fact]
    public async Task Disconnect_ClosesTheInterface_AndClearsWhatWasBuilt()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        int changes = 0;
        connection.Changed += () => changes++;
        Assert.True(await connection.ConnectAsync(MockSelection()));

        connection.Disconnect();

        Assert.False(connection.IsConnected);
        Assert.Null(connection.Device);
        Assert.Null(connection.Vehicle);
        Assert.Equal(DeviceSelection.None, connection.Selection);
        Assert.Equal("Not connected", connection.Description);
        Assert.Equal(2, changes);   // once for connecting, once for disconnecting
    }

    [Fact]
    public async Task Reinitialize_StartsTheOpenInterfaceAgain_WithoutChoosingIt()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);

        Assert.False(await connection.ReinitializeAsync());   // nothing open yet

        Assert.True(await connection.ConnectAsync(MockSelection()));
        Assert.True(await connection.ReinitializeAsync());
        Assert.True(connection.IsConnected);
    }

    [Fact]
    public async Task Enable4x_AppliesToTheVehicleOnConnect_AndRaisesChangedWhenTurned()
    {
        // The 4x switch starts from what the configuration remembers; start it from a known state (in memory only).
        DeviceConfiguration.Settings.Enable4xReadWrite = false;

        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        int changes = 0;
        connection.Changed += () => changes++;

        connection.Enable4x = true;      // one
        Assert.True(await connection.ConnectAsync(MockSelection()));    // two
        Assert.True(connection.Vehicle!.Enable4xReadWrite);
        Assert.EndsWith(" (4x enabled)", connection.Description);

        connection.Enable4x = false;     // three
        Assert.False(connection.Vehicle.Enable4xReadWrite);
        Assert.Equal("Mock device", connection.Description);
        Assert.Equal(3, changes);
    }

    [Fact]
    public async Task ConnectSaved_WithNothingUsableSaved_ConnectsNothing()
    {
        // The remembered choice is read from the per-user configuration; whatever is on this machine right now, the test
        // puts a choice that names nothing there first (in memory only - nothing is written back).
        DeviceConfiguration.Settings.DeviceCategory = "DeviceCategory";
        DeviceConfiguration.Settings.J2534DeviceType = "J2534DeviceType";
        DeviceConfiguration.Settings.SerialPort = "SerialPort";
        DeviceConfiguration.Settings.SerialPortDeviceType = "SerialPortDeviceType";

        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);

        Assert.False(await connection.ConnectSavedAsync());
        Assert.False(connection.IsConnected);
    }

    [Fact]
    public async Task ConnectSaved_WithAUsableChoice_ConnectsToItWithoutAsking()
    {
        DeviceConfiguration.Settings.DeviceCategory = DeviceConfiguration.Constants.DeviceCategorySerial;
        DeviceConfiguration.Settings.J2534DeviceType = string.Empty;
        DeviceConfiguration.Settings.SerialPort = MockPort.PortName;
        DeviceConfiguration.Settings.SerialPortDeviceType = MockDevice.DeviceType;

        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);

        Assert.True(await connection.ConnectSavedAsync());
        Assert.True(connection.IsConnected);
        Assert.IsType<MockDevice>(connection.Device);
    }

    [Fact]
    public void SaveSelectionToSettings_WithNoConnection_DoesNothing()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);

        // Nothing connected: nothing to save, and no settings file written for a mock device to pollute.
        connection.SaveSelectionToSettings();
        Assert.False(connection.IsConnected);
    }

    /// <summary>An interface that answers the first Initialize and then stops answering: the re-initialize case.</summary>
    private sealed class HangsAfterFirstInitialize : MockDevice
    {
        private int calls;
        public HangsAfterFirstInitialize(ILogger logger) : base(new MockPort(logger), logger) { }

        public override Task<bool> Initialize() =>
            ++this.calls == 1 ? Task.FromResult(true) : new TaskCompletionSource<bool>().Task;
    }

    /// <summary>An interface that never answers an Initialize: a defunct port that opens but never says anything.</summary>
    private sealed class HangsForever : MockDevice
    {
        public HangsForever(ILogger logger) : base(new MockPort(logger), logger) { }

        public override Task<bool> Initialize() => new TaskCompletionSource<bool>().Task;
    }

    [Fact]
    public async Task Connect_GivesUp_WhenTheDeviceNeverAnswers_InsteadOfWaitingForever()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log) { InitializeTimeout = TimeSpan.FromMilliseconds(250) };
        HangsForever device = new HangsForever(log);

        // If the service ever waited on the Initialize after all, the guard below fails the test rather than hanging it.
        bool connected = await connection.OpenDeviceAsync(device, "the hung device").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(connected);
        Assert.False(connection.IsConnected);    // the half-open interface was released, not kept
        Assert.Contains(log.Entries, e => !e.IsDebug && e.Message.Contains("did not answer within"));
    }

    [Fact]
    public async Task Reinitialize_GivesUp_WhenTheDeviceStopsAnswering_AndLeavesItOpen()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log) { InitializeTimeout = TimeSpan.FromMilliseconds(250) };
        HangsAfterFirstInitialize device = new HangsAfterFirstInitialize(log);

        Assert.True(await connection.OpenDeviceAsync(device, "the device"));
        bool again = await connection.ReinitializeAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(again);
        Assert.True(connection.IsConnected);    // it stays open either way; the page offers Disconnect
        Assert.Contains(log.Entries, e => !e.IsDebug && e.Message.Contains("did not answer within"));
    }
}
