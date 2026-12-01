using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using J2534DotNet;
using PcmHacking;
using PcmSuite.App.Services;

namespace PcmSuite.App.Pages.Vehicle;

/// <summary>
/// The app's own device picker: a serial port and device type, or a J2534 device, and the 4x switch. This is the new
/// app's version, built on PortDiscovery, DeviceCatalog and J2534DeviceFinder, because PCM Hammer's picker lives in a
/// screen project this app must not reference (rule 1). It only ever *chooses*: the interface is opened by the
/// ConnectionService once the choice is accepted, so nothing here talks to hardware.
/// </summary>
public partial class DevicePickerViewModel : ObservableObject
{
    private readonly AppLog log;
    private readonly DeviceSelection saved;
    private readonly bool savedEnable4x;

    // Where the lists come from. The real sources walk Windows (WMI for the ports, the registry, installed J2534
    // drivers), which a test cannot do, so the tests hand over their own lists - which is also how the mock interface
    // gets into a picker under test. They are set in the constructor: an initializer cannot use this.log.
    public Func<IEnumerable<SerialPortInfo>> PortSource { get; init; }

    public Func<IEnumerable<DeviceDescriptor>> DeviceTypeSource { get; init; }

    public Func<IEnumerable<J2534Device>> J2534Source { get; init; }

    /// <summary>
    /// The probe that identifies what is plugged into a port: opens it, asks, and answers with the device (which the
    /// caller disposes afterwards, so Connect can open the port again). The tests hand over a fake; the app uses PCM
    /// Hammer's AutoDetectSerialDevice, which is what its own picker's Auto detect does. Settable so a test can swap in
    /// one that finds nothing or fails.
    /// </summary>
    public Func<string, Task<Device?>> AutoDetectSource { get; set; }

    public DevicePickerViewModel(AppLog log, DeviceSelection saved, bool savedEnable4x)
    {
        this.log = log;
        this.saved = saved;
        this.savedEnable4x = savedEnable4x;
        this.PortSource = () => PortDiscovery.GetPorts(this.log);
        this.DeviceTypeSource = () => DeviceCatalog.OfferedDevices;
        this.J2534Source = () => J2534DeviceFinder.FindInstalledJ2534DLLs(this.log);
        this.AutoDetectSource = portName => DeviceFactory.AutoDetectSerialDevice(portName, this.log);
    }

    public System.Collections.ObjectModel.ObservableCollection<SerialPortInfo> SerialPorts { get; } = new();

    public System.Collections.ObjectModel.ObservableCollection<DeviceDescriptor> SerialDeviceTypes { get; } = new();

    public System.Collections.ObjectModel.ObservableCollection<J2534Device> J2534Devices { get; } = new();

    public IReadOnlyList<string> Categories { get; } = new[]
    {
        DeviceConfiguration.Constants.DeviceCategorySerial,
        DeviceConfiguration.Constants.DeviceCategoryJ2534,
    };

    [ObservableProperty]
    public partial string DeviceCategory { get; set; } = DeviceConfiguration.Constants.DeviceCategorySerial;

    [ObservableProperty]
    public partial bool IsSerial { get; set; } = true;

    [ObservableProperty]
    public partial SerialPortInfo? SelectedPort { get; set; }

    [ObservableProperty]
    public partial DeviceDescriptor? SelectedDeviceType { get; set; }

    [ObservableProperty]
    public partial J2534Device? SelectedJ2534 { get; set; }

    [ObservableProperty]
    public partial bool Enable4x { get; set; }

    [ObservableProperty]
    public partial bool Detecting { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Looking for interfaces...";

    partial void OnDeviceCategoryChanged(string value) => this.IsSerial = value == DeviceConfiguration.Constants.DeviceCategorySerial;

    /// <summary>
    /// Fill the lists and pre-fill the choice with whatever is remembered. The port and driver searches get a few
    /// seconds each: walking Windows can hang on a stuck device, and a picker that never opens helps nobody.
    /// </summary>
    public async Task InitializeAsync()
    {
        foreach (DeviceDescriptor deviceType in this.DeviceTypeSource())
        {
            this.SerialDeviceTypes.Add(deviceType);
        }

        try
        {
            List<SerialPortInfo> ports = new List<SerialPortInfo>();
            Task<List<SerialPortInfo>> portsTask = Task.Run(() => this.PortSource().ToList());
            if (await portsTask.AwaitWithTimeout(TimeSpan.FromSeconds(5)))
            {
                foreach (SerialPortInfo port in portsTask.Result)
                {
                    this.SerialPorts.Add(port);
                }
            }
            else
            {
                this.Status = "Listing the serial ports took too long. Close any program using one and open this window again.";
            }

            List<J2534Device> j2534 = new List<J2534Device>();
            Task<List<J2534Device>> j2534Task = Task.Run(() => this.J2534Source().ToList());
            if (await j2534Task.AwaitWithTimeout(TimeSpan.FromSeconds(5)))
            {
                foreach (J2534Device device in j2534Task.Result)
                {
                    this.J2534Devices.Add(device);
                }
            }
        }
        catch (Exception exception)
        {
            // A faulted search (WMI or a J2534 driver misbehaving) must say so, not just leave an empty list.
            this.Status = "Unable to list interfaces: " + exception.Message;
            this.log.AddDebugMessage("Interface listing failed: " + exception);
        }

        // What was used last, if it is still on offer.
        if (this.saved.Category == DeviceConfiguration.Constants.DeviceCategoryJ2534)
        {
            this.DeviceCategory = DeviceConfiguration.Constants.DeviceCategoryJ2534;
            this.SelectedJ2534 = this.J2534Devices.FirstOrDefault(d => d.Name == this.saved.J2534DeviceType);
        }
        else
        {
            this.SelectedPort = this.SerialPorts.FirstOrDefault(p => p.PortName == this.saved.SerialPort);
            this.SelectedDeviceType = this.SerialDeviceTypes.FirstOrDefault(t => t.Key == this.saved.SerialPortDeviceType);
        }

        this.Enable4x = this.savedEnable4x;

        if (this.Status == "Looking for interfaces...")
        {
            this.Status = "Found " + this.SerialPorts.Count + " serial port(s) and " + this.J2534Devices.Count +
                          " J2534 driver(s). Choose the interface, then press Connect.";
        }
    }

    /// <summary>
    /// Probe the chosen port and see what answers, as PCM Hammer's picker does: opens the port, asks what is there, and
    /// picks the matching device type. The probe's device is disposed afterwards, so Connect can open the port again.
    /// </summary>
    [RelayCommand]
    private async Task AutoDetectAsync()
    {
        if (this.Detecting)
        {
            return;
        }

        if (this.DeviceCategory != DeviceConfiguration.Constants.DeviceCategorySerial || this.SelectedPort == null)
        {
            this.Status = "Choose the serial port the interface is on, then press Auto detect.";
            return;
        }

        string port = this.SelectedPort.PortName ?? string.Empty;
        this.Detecting = true;
        try
        {
            this.Status = "Looking for an interface on " + port + " (a few seconds)...";
            Device? detected = await Task.Run(() => this.AutoDetectSource(port));

            if (detected == null)
            {
                this.Status = "Nothing identified on " + port + ". Check the interface is plugged in and powered, or choose the device type by hand.";
                return;
            }

            // The probe opened the port; let go of what it found so Connect can open the port again.
            string type = detected.GetDeviceType();
            detected.Dispose();

            // The detector names devices its own way ("OBDX Pro VT"); match that back onto the picker's list - exactly,
            // then by prefix, which covers the model-specific names built on a catalog key.
            DeviceDescriptor? descriptor = this.SerialDeviceTypes.FirstOrDefault(t => t.Key == type)
                ?? this.SerialDeviceTypes.FirstOrDefault(t => type.StartsWith(t.Key, StringComparison.Ordinal));

            if (descriptor == null)
            {
                this.Status = "Found " + type + " on " + port + ", which is not in this picker's list; choose the type by hand.";
                return;
            }

            this.SelectedDeviceType = descriptor;
            this.Status = "Found " + descriptor.DisplayName + " on " + port + ". Press Connect.";
        }
        catch (Exception exception)
        {
            this.Status = "Auto detect failed on " + port + ": " + exception.Message;
            this.log.AddDebugMessage("Auto detect failed: " + exception);
        }
        finally
        {
            this.Detecting = false;
        }
    }

    /// <summary>The choice as a DeviceSelection, or null with the status saying what is missing.</summary>
    public DeviceSelection? BuildSelection()
    {
        if (this.DeviceCategory == DeviceConfiguration.Constants.DeviceCategoryJ2534)
        {
            if (this.SelectedJ2534 == null)
            {
                this.Status = "Choose a J2534 device first.";
                return null;
            }

            return new DeviceSelection(
                DeviceConfiguration.Constants.DeviceCategoryJ2534, this.SelectedJ2534.Name, string.Empty, string.Empty);
        }

        if (this.SelectedPort == null || this.SelectedDeviceType == null)
        {
            this.Status = "Choose a serial port and a device type first.";
            return null;
        }

        return new DeviceSelection(
            DeviceConfiguration.Constants.DeviceCategorySerial,
            string.Empty,
            this.SelectedPort.PortName,
            this.SelectedDeviceType.Key);
    }
}
