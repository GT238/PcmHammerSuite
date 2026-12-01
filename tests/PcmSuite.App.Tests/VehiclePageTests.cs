using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using PcmSuite.App.Pages.Vehicle;
using PcmSuite.App.Services;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The Vehicle page itself, shown in a headless window: what the person sees comes from the view model, and these tests
/// check the page really shows it (bindings intact, buttons following the connection) rather than trusting the view model
/// alone.
/// </summary>
public class VehiclePageTests : IDisposable
{
    private readonly string? oldData;
    private readonly string? oldDocs;

    public VehiclePageTests()
    {
        // A scratch place for settings and projects, as in the view model tests; this collection runs one class at a time
        // because the variables are process-wide.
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
    public async Task ThePage_ShowsTheVehicleDetails_AndTheButtonsFollowTheConnection()
    {
        _ = HeadlessUi.Session;

        AppLog log = new AppLog();
        ConnectionService connection = new ConnectionService(log);
        VehicleViewModel viewModel = new VehicleViewModel(log, connection, new BusLease(log), new ProjectService())
        {
            PickDevice = () => Task.FromResult<(PcmHacking.DeviceSelection, bool)?>(
                (new PcmHacking.DeviceSelection(
                    PcmHacking.DeviceConfiguration.Constants.DeviceCategorySerial,
                    string.Empty,
                    PcmHacking.MockPort.PortName,
                    PcmHacking.MockDevice.DeviceType), false)),
        };

        viewModel.SaveChoice = () => { };    // never the per-user configuration

        // Connect off the UI thread first (the commands run there in the app); the page is only for looking at.
        await viewModel.ChooseInterfaceCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsConnected);

        List<string> texts = HeadlessUi.Session.Dispatch(
            () =>
            {
                VehiclePage page = new VehiclePage { DataContext = viewModel };
                Window window = new Window { Content = page, Width = 1100, Height = 900 };
                window.Show();

                List<string> shown = page.GetLogicalDescendants().OfType<TextBlock>()
                    .Select(t => t.Text ?? string.Empty)
                    .ToList();
                Button connect = page.GetLogicalDescendants().OfType<Button>()
                    .Single(b => b.Name == "Connect");
                Button disconnect = page.GetLogicalDescendants().OfType<Button>()
                    .Single(b => b.Name == "Disconnect");

                var result = new List<string>(shown) { connect.IsEnabled.ToString(), disconnect.IsEnabled.ToString() };
                window.Close();
                return result;
            },
            CancellationToken.None).GetAwaiter().GetResult();

        // The details the mock PCM gave, shown on the page, and the buttons in their connected state.
        Assert.Contains("12345ABCDEF123456", texts);
        Assert.Contains("12593358", texts);
        Assert.Contains("Mock device", texts);
        Assert.Equal("False", texts[^2]);    // Connect is off while connected
        Assert.Equal("True", texts[^1]);     // Disconnect is on while connected
    }
}
