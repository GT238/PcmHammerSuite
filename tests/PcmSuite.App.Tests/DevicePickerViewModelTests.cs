using J2534DotNet;
using PcmHacking;
using PcmSuite.App.Pages.Vehicle;
using PcmSuite.App.Services;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The app's own device picker: it lists what the sources find, pre-fills the remembered choice, and turns a choice into a
/// DeviceSelection. It never opens anything - the tests inject their lists (with PCM Hammer's mock among them) and check
/// the selection that comes out.
/// </summary>
public class DevicePickerViewModelTests
{
    private static DeviceSelection MockSelection() => new DeviceSelection(
        DeviceConfiguration.Constants.DeviceCategorySerial, string.Empty, MockPort.PortName, MockDevice.DeviceType);

    private static DevicePickerViewModel PickerWithMock(DeviceSelection? saved = null, bool savedEnable4x = false)
    {
        DevicePickerViewModel picker = new DevicePickerViewModel(
            new AppLog(),
            saved ?? DeviceSelection.None,
            savedEnable4x)
        {
            PortSource = () => new[] { new SerialPortInfo(MockPort.PortName) },
            DeviceTypeSource = () => new[]
            {
                new DeviceDescriptor(OBDXProDevice.DeviceType, "OBDX Pro", new[] { BusProtocol.VPW }),
                new DeviceDescriptor(MockDevice.DeviceType, "Mock serial", new[] { BusProtocol.VPW }),
            },
            J2534Source = () => Array.Empty<J2534Device>(),
        };

        return picker;
    }

    [Fact]
    public async Task Initialize_ListsTheSources_AndPrefillsTheRememberedChoice()
    {
        DevicePickerViewModel picker = PickerWithMock(saved: MockSelection(), savedEnable4x: true);
        await picker.InitializeAsync();

        Assert.Equal("Serial", picker.DeviceCategory);
        Assert.True(picker.IsSerial);
        Assert.Equal(MockPort.PortName, picker.SelectedPort?.PortName);
        Assert.Equal(MockDevice.DeviceType, picker.SelectedDeviceType?.Key);
        Assert.True(picker.Enable4x);
    }

    [Fact]
    public async Task BuildSelection_TurnsTheChoiceIntoASelection_TheConnectionServiceCanOpen()
    {
        DevicePickerViewModel picker = PickerWithMock();
        await picker.InitializeAsync();
        picker.SelectedPort = picker.SerialPorts.Single();
        picker.SelectedDeviceType = picker.SerialDeviceTypes.Single(t => t.Key == MockDevice.DeviceType);
        picker.Enable4x = true;

        DeviceSelection? selection = picker.BuildSelection();

        Assert.NotNull(selection);
        Assert.Equal(MockSelection(), selection);
        Assert.True(picker.Enable4x);
    }

    [Fact]
    public async Task BuildSelection_WithNoPortChosen_SaysWhatIsMissing_AndOffersNothing()
    {
        DevicePickerViewModel picker = PickerWithMock();
        await picker.InitializeAsync();
        picker.SelectedDeviceType = picker.SerialDeviceTypes.First();
        picker.SelectedPort = null;

        Assert.Null(picker.BuildSelection());
        Assert.Contains("serial port", picker.Status);
    }

    /// <summary>The mock interface, answering GetDeviceType the way real detectors name what they find.</summary>
    private sealed class DetectedMockDevice : MockDevice
    {
        public DetectedMockDevice(ILogger logger) : base(new MockPort(logger), logger) { }

        public override string GetDeviceType() => MockDevice.DeviceType;
    }

    private static async Task<DevicePickerViewModel> InitializedPicker(DeviceSelection? saved = null, bool savedEnable4x = false)
    {
        DevicePickerViewModel picker = PickerWithMock(saved, savedEnable4x);
        await picker.InitializeAsync();
        picker.SelectedPort = picker.SerialPorts.Single();
        return picker;
    }

    [Fact]
    public async Task AutoDetect_IdentifiesWhatIsOnThePort_AndSelectsItsType()
    {
        DevicePickerViewModel picker = await InitializedPicker();
        picker.AutoDetectSource = portName =>
        {
            Assert.Equal(MockPort.PortName, portName);    // it probes the port that was chosen
            return Task.FromResult<Device?>(new DetectedMockDevice(new AppLog()));
        };

        await picker.AutoDetectCommand.ExecuteAsync(null);

        Assert.Equal(MockDevice.DeviceType, picker.SelectedDeviceType?.Key);    // the type is chosen for you
        Assert.Contains("Found", picker.Status);
        Assert.False(picker.Detecting);
    }

    [Fact]
    public async Task AutoDetect_WithNoPortChosen_SaysToChooseOne()
    {
        DevicePickerViewModel picker = PickerWithMock();
        await picker.InitializeAsync();    // no port selected

        await picker.AutoDetectCommand.ExecuteAsync(null);

        Assert.Contains("serial port", picker.Status);
        Assert.False(picker.Detecting);
    }

    [Fact]
    public async Task AutoDetect_WithNothingAnswering_SaysSo_AndLeavesTheChoiceAlone()
    {
        DevicePickerViewModel picker = await InitializedPicker();
        DeviceDescriptor? before = picker.SelectedDeviceType;
        picker.AutoDetectSource = _ => Task.FromResult<Device?>(null);

        await picker.AutoDetectCommand.ExecuteAsync(null);

        Assert.Contains("Nothing identified", picker.Status);
        Assert.Equal(before, picker.SelectedDeviceType);
    }

    [Fact]
    public async Task AutoDetect_Failure_IsReported_NotThrown()
    {
        DevicePickerViewModel picker = await InitializedPicker();
        picker.AutoDetectSource = _ => Task.FromException<Device?>(new InvalidOperationException("port wedged"));

        await picker.AutoDetectCommand.ExecuteAsync(null);

        Assert.Contains("failed", picker.Status);
        Assert.Contains("port wedged", picker.Status);
        Assert.False(picker.Detecting);
    }

    [Fact]
    public async Task Initialize_SaysWhatItFound()
    {
        DevicePickerViewModel picker = PickerWithMock();
        await picker.InitializeAsync();

        Assert.Contains("Found 1 serial port(s)", picker.Status);
    }

    [Fact]
    public async Task J2534_Selection_UsesTheChosenDevice_AndLeavesSerialBehind()
    {
        DevicePickerViewModel picker = PickerWithMock();
        await picker.InitializeAsync();
        picker.DeviceCategory = DeviceConfiguration.Constants.DeviceCategoryJ2534;
        Assert.False(picker.IsSerial);    // the serial panel hides when J2534 is chosen

        picker.SelectedJ2534 = new J2534Device { Name = "Test pass-through", Vendor = "Test" };

        DeviceSelection? selection = picker.BuildSelection();
        Assert.NotNull(selection);
        Assert.Equal(DeviceConfiguration.Constants.DeviceCategoryJ2534, selection!.Category);
        Assert.Equal("Test pass-through", selection.J2534DeviceType);
    }

    [Fact]
    public async Task BuildSelection_WithNoJ2534Chosen_SaysWhatIsMissing()
    {
        DevicePickerViewModel picker = PickerWithMock();
        await picker.InitializeAsync();
        picker.DeviceCategory = DeviceConfiguration.Constants.DeviceCategoryJ2534;

        Assert.Null(picker.BuildSelection());
        Assert.Contains("J2534", picker.Status);
    }
}
