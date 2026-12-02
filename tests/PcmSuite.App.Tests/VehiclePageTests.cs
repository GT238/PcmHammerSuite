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
[Collection("scratch folders")]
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

        (List<string> Texts, bool ConnectEnabled, bool DisconnectEnabled, double[] LabelRows) shown =
            HeadlessUi.Session.Dispatch(
                () =>
                {
                    VehiclePage page = new VehiclePage { DataContext = viewModel };
                    Window window = new Window { Content = page, Width = 1100, Height = 900 };
                    window.Show();
                    window.UpdateLayout();    // a real layout pass, so positions mean something

                    List<string> texts = page.GetLogicalDescendants().OfType<TextBlock>()
                        .Select(t => t.Text ?? string.Empty)
                        .ToList();

                    // The vehicle-details grid must lay its rows out top to bottom, not stack them in one row.
                    double[] rows = IdentityLabels.Select(name =>
                            page.GetLogicalDescendants().OfType<TextBlock>()
                                .First(t => t.Text == name).Bounds.Position.Y)
                        .ToArray();

                    bool connect = page.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "Connect").IsEnabled;
                    bool disconnect = page.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "Disconnect").IsEnabled;

                    window.Close();
                    return (texts, connect, disconnect, rows);
                },
                CancellationToken.None).GetAwaiter().GetResult();

        // The details the mock PCM gave, shown on the page, and the buttons in their connected state.
        Assert.Contains("12345ABCDEF123456", shown.Texts);
        Assert.Contains("12593358", shown.Texts);
        Assert.Contains("Mock device", shown.Texts);
        Assert.False(shown.ConnectEnabled);      // Connect is off while connected
        Assert.True(shown.DisconnectEnabled);    // Disconnect is on while connected

        // Each label below the one before it: nine rows on the page, not nine labels painted over each other.
        double previous = -1;
        for (int row = 0; row < IdentityLabels.Length; row++)
        {
            Assert.True(shown.LabelRows[row] > previous,
                $"The '{IdentityLabels[row]}' row is not laid out below the one before it (y = {shown.LabelRows[row]}).");
            previous = shown.LabelRows[row];
        }
    }

    /// <summary>The vehicle-details grid's row labels, in the order they appear on the page.</summary>
    private static readonly string[] IdentityLabels =
    {
        "Type",
        "Operating system",
        "VIN",
        "Calibration ID",
        "Hardware ID",
        "Serial number",
        "Broadcast code",
        "Manufacturer counter",
        "Battery voltage",
    };
}
