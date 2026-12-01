using PcmHacking;
using PcmSuite.App.Services;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The connection service owns the one Device and the Vehicle built on it. PCM Hammer's MockDevice stands in for the
/// interface, reached the same way the app reaches real hardware: through DeviceFactory with a DeviceSelection naming the
/// mock port. The saving of a choice to settings is not tested here: it writes the per-user configuration, which tests
/// must not fill with mock devices.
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
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        int changes = 0;
        connection.Changed += () => changes++;

        connection.Enable4x = true;
        Assert.True(await connection.ConnectAsync(MockSelection()));
        Assert.True(connection.Vehicle!.Enable4xReadWrite);
        Assert.EndsWith(" (4x enabled)", connection.Description);

        connection.Enable4x = false;
        Assert.False(connection.Vehicle.Enable4xReadWrite);
        Assert.Equal("Mock device", connection.Description);
        Assert.Equal(2, changes);   // once for turning 4x on, once for off (the connect does not raise for it)
    }

    [Fact]
    public async Task ConnectSaved_WithNothingUsableSaved_ConnectsNothing()
    {
        // The per-user configuration for this test host has never been saved, so the defaults name no interface. (If a
        // Save test ever ran before this one it would have written one: that is why there is no Save test.)
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);

        Assert.False(await connection.ConnectSavedAsync());
        Assert.False(connection.IsConnected);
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
}
