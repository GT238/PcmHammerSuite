using PcmHacking;
using PcmSuite.App.Pages.TroubleCodes;
using PcmSuite.App.Services;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The Trouble codes page's view model: read the mock PCM's codes and show them. The mock has none, so clearing stays
/// disabled; a real clear is bench work. The page itself is no longer part of the Log page, so these run without one.
/// </summary>
public class TroubleCodesViewModelTests
{
    private static DeviceSelection MockSelection() => new DeviceSelection(
        DeviceConfiguration.Constants.DeviceCategorySerial, string.Empty, MockPort.PortName, MockDevice.DeviceType);

    [Fact]
    public async Task Read_WithTheLogIdle_ReportsWhatItFound()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        Assert.True(await connection.ConnectAsync(MockSelection()));

        TroubleCodesViewModel viewModel = new TroubleCodesViewModel(log, connection, () => null);
        await viewModel.ReadCommand.ExecuteAsync(null);

        // The mock has no real codes to report; what matters is that the read completes, says what it found, and
        // leaves the page idle.
        Assert.False(viewModel.Busy);
        Assert.Contains("trouble code", viewModel.Status);
        Assert.True(viewModel.Status.StartsWith("No trouble codes.") ||
                    char.IsDigit(viewModel.Status[0]));
        Assert.False(viewModel.CanClearCodes);
    }

    [Fact]
    public async Task Clear_WithNoCodesRead_DoesNotEvenAsk()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        Assert.True(await connection.ConnectAsync(MockSelection()));

        TroubleCodesViewModel viewModel = new TroubleCodesViewModel(log, connection, () => null);
        bool asked = false;
        viewModel.PromptYesNo = (_, _) =>
        {
            asked = true;
            return Task.FromResult(true);
        };

        await viewModel.ClearCommand.ExecuteAsync(null);

        Assert.False(asked);
        Assert.False(viewModel.Busy);
    }

    [Fact]
    public async Task Disconnecting_ForgetsTheCodesAndDisablesClearing()
    {
        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        Assert.True(await connection.ConnectAsync(MockSelection()));

        TroubleCodesViewModel viewModel = new TroubleCodesViewModel(log, connection, () => null);
        await viewModel.ReadCommand.ExecuteAsync(null);

        connection.Disconnect();

        Assert.False(viewModel.IsConnected);
        Assert.Empty(viewModel.Codes);
        Assert.False(viewModel.CanClearCodes);
        Assert.Contains("Connect", viewModel.Status);
    }
}
