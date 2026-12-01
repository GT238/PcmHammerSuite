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
