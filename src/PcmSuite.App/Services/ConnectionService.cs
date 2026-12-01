using PcmHacking;

namespace PcmSuite.App.Services;

/// <summary>
/// The app's one connection to the vehicle: one Device, and the Vehicle built on it, that every page shares. Built exactly as
/// PCM Hammer builds its own (see InitializeDeviceAndVehicle in its MainWindowViewModel), but owned here rather than by a
/// screen, so no page can open or close the interface behind the others' backs. The interface's own messages, debug ones
/// included, go to the app log: the current suite drops the debug half when its screens share a connection, and that half is
/// what diagnoses an interface that will not answer.
/// </summary>
public sealed class ConnectionService
{
    private readonly AppLog log;

    // The 4x read/write setting, kept here so it survives a disconnect and applies to the next connection.
    private bool enable4x;

    public ConnectionService(AppLog log)
    {
        this.log = log;

        // The 4x switch is part of the saved choice (the same settings the device selection comes back from), so the app
        // reconnects the way the last session was set up. PCM Hammer's own default is on.
        this.enable4x = DeviceConfiguration.Settings.Enable4xReadWrite;
    }

    /// <summary>The open interface, or null.</summary>
    public Device? Device { get; private set; }

    /// <summary>
    /// The operating system the connected PCM reported, when it has been asked. Set by whichever page reads the vehicle's
    /// details (or the Log page's own identify), and cleared when the interface closes - the next connection is a
    /// different PCM until it says otherwise.
    /// </summary>
    public uint? OperatingSystemId { get; private set; }

    /// <summary>Remember the operating system a query returned, so no other page has to ask again.</summary>
    public void NoteOperatingSystemId(uint osid)
    {
        this.OperatingSystemId = osid;
    }

    /// <summary>The vehicle on that interface: what pages query, read, write and log through. Null until connected.</summary>
    public Vehicle? Vehicle { get; private set; }

    /// <summary>What the interface was opened as; None when it is closed.</summary>
    public DeviceSelection Selection { get; private set; } = DeviceSelection.None;

    /// <summary>Raised whenever the connection changes, on the thread that changed it.</summary>
    public event Action? Changed;

    public bool IsConnected => this.Device != null;

    /// <summary>What to show in the status line.</summary>
    public string Description => this.Device == null
        ? "Not connected"
        : this.Device.GetDeviceType() + (this.Enable4x ? " (4x enabled)" : string.Empty);

    /// <summary>How long to wait for the interface to answer an Initialize. A defunct port can open and never answer;
    /// ten seconds is the limit PCM Hammer's Vehicle.ResetConnection uses for the same reason.</summary>
    public TimeSpan InitializeTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The 4x read/write setting: on, the interface talks four times faster once the PCM agrees to it.</summary>
    public bool Enable4x
    {
        get => this.enable4x;
        set
        {
            if (this.enable4x == value)
            {
                return;
            }

            this.enable4x = value;
            if (this.Vehicle != null)
            {
                this.Vehicle.Enable4xReadWrite = value;
            }

            this.Changed?.Invoke();
        }
    }

    /// <summary>
    /// Open the interface the selection names and build the vehicle on it. False (still disconnected) when it could not be
    /// opened; an already-open interface is closed first, because two devices on one interface is an access denial on serial
    /// and worse on J2534, and the app only ever wants one anyway.
    /// </summary>
    public async Task<bool> ConnectAsync(DeviceSelection selection)
    {
        if (this.Device != null)
        {
            this.Disconnect();
        }

        Device? device = DeviceFactory.CreateDevice(selection, this.log);
        if (device == null)
        {
            this.log.AddUserMessage("Unable to open " + selection.Describe() + ".");
            return false;
        }

        if (!await this.OpenDeviceAsync(device, selection.Describe()))
        {
            return false;
        }

        this.Selection = selection;
        return true;
    }

    /// <summary>
    /// Open an interface that is already built: initialize it within the limit and, on success, build the vehicle on it.
    /// The selection path builds the device first and comes here; the tests come here directly to try devices of their
    /// own, such as one whose Initialize never finishes. False leaves the connection closed. (The tests' devices have no
    /// selection, so Selection stays None for them.)
    /// </summary>
    internal async Task<bool> OpenDeviceAsync(Device device, string description)
    {
        InitializeOutcome outcome;
        try
        {
            outcome = await this.InitializeInTime(device);
        }
        catch (Exception exception)
        {
            this.log.AddUserMessage("Unable to initialize " + description + ": " + exception.Message);
            this.log.AddDebugMessage(exception.ToString());
            device.Dispose();    // an initialize that failed is not coming back; the port is released regardless
            return false;
        }

        if (outcome != InitializeOutcome.Ok)
        {
            this.log.AddUserMessage(outcome == InitializeOutcome.TimedOut
                ? this.TimeoutMessage
                : "Unable to initialize " + description + ".");

            // The timed-out Initialize is still unwinding on its own; the port is released anyway, which is what PCM
            // Hammer does after its ResetConnection gives up.
            device.Dispose();
            return false;
        }

        // One protocol engine shared by the vehicle and its tool-present notifier, as PCM Hammer does it. The kernel base
        // path is empty on a desktop app: the library then looks for kernels beside the program, where the build puts them.
        Protocol protocol = new Protocol();
        ToolPresentNotifier notifier = new ToolPresentNotifier(device, protocol, this.log);
        Vehicle vehicle = new Vehicle(device, protocol, this.log, notifier, string.Empty)
        {
            Enable4xReadWrite = this.Enable4x,
        };

        this.Device = device;
        this.Vehicle = vehicle;
        this.log.AddUserMessage("Connected to " + description + (this.Enable4x ? " (4x enabled)." : "."));
        this.log.AddDebugMessage("Vehicle pipeline established for: " + device.GetDeviceType());
        this.Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Connect to the interface saved in the settings (the choice DeviceFactory reads back with SelectionFromSettings), so
    /// the app comes up on the interface it used last. False when nothing usable is saved or it does not open; the Vehicle
    /// page then asks which interface to use, as it would with none saved.
    /// </summary>
    public Task<bool> ConnectSavedAsync()
    {
        DeviceSelection saved = DeviceFactory.SelectionFromSettings();
        if (!saved.IsUsable)
        {
            return Task.FromResult(false);
        }

        return this.ConnectAsync(saved);
    }

    /// <summary>
    /// Save the current selection and the 4x setting as the ones to use at the next start. Called once the Vehicle page has
    /// an interface that works, mirroring PCM Hammer's picker, which saves what it accepted.
    /// </summary>
    public void SaveSelectionToSettings()
    {
        if (this.Selection == DeviceSelection.None)
        {
            return;
        }

        DeviceConfiguration.Settings.DeviceCategory = this.Selection.Category;
        DeviceConfiguration.Settings.J2534DeviceType = this.Selection.J2534DeviceType;
        DeviceConfiguration.Settings.SerialPort = this.Selection.SerialPort;
        DeviceConfiguration.Settings.SerialPortDeviceType = this.Selection.SerialPortDeviceType;
        DeviceConfiguration.Settings.Enable4xReadWrite = this.Enable4x;
        DeviceConfiguration.Save(this.log);
    }

    /// <summary>
    /// Start the open interface again without choosing it again (after it stopped answering, say). A shared interface is
    /// never reset between operations the way one that a screen opens and closes would be, so this is what PCM Hammer's own
    /// Connect would have done. False if it does not come back; it stays open either way.
    /// </summary>
    public async Task<bool> ReinitializeAsync()
    {
        if (this.Device == null)
        {
            return false;
        }

        InitializeOutcome outcome;
        try
        {
            outcome = await this.InitializeInTime(this.Device);
        }
        catch (Exception exception)
        {
            this.log.AddUserMessage("The interface did not re-initialize: " + exception.Message);
            this.log.AddDebugMessage(exception.ToString());
            this.Changed?.Invoke();
            return false;
        }

        bool ok = outcome == InitializeOutcome.Ok;
        this.log.AddUserMessage(ok
            ? "Interface re-initialized."
            : outcome == InitializeOutcome.TimedOut
                ? this.TimeoutMessage + " Disconnect and connect again."
                : "The interface did not re-initialize. Disconnect and connect again, and check it is plugged in and not in use elsewhere.");
        this.Changed?.Invoke();
        return ok;
    }

    /// <summary>
    /// Move the interface to another bus protocol. The Logger logs over VPW, and a shared interface may be left on CAN
    /// by another screen's operation (a CAN PCM's read or write ends on CAN).
    /// </summary>
    public async Task SetProtocol(BusProtocol protocol)
    {
        if (this.Device != null)
        {
            await this.Device.SetProtocol(protocol);
        }
    }

    /// <summary>Close the interface. Whatever held a BusLease has finished with it before this is called.</summary>
    public void Disconnect()
    {
        if (this.Device == null)
        {
            return;
        }

        this.log.AddUserMessage("Disconnected from " + this.Selection.Describe() + ".");
        try
        {
            this.Device.Dispose();
        }
        catch
        {
            // Best effort: the port is being released regardless.
        }

        this.Device = null;
        this.Vehicle = null;
        this.Selection = DeviceSelection.None;
        this.OperatingSystemId = null;
        this.Changed?.Invoke();
    }

    /// <summary>What came of an Initialize: it answered (Ok), refused, or did not answer within the limit (TimedOut).</summary>
    private enum InitializeOutcome
    {
        Ok,
        Refused,
        TimedOut,
    }

    private string TimeoutMessage =>
        "The interface did not answer within " + (int)this.InitializeTimeout.TotalSeconds +
        " seconds. Check it is plugged in, powered, and not in use elsewhere.";

    /// <summary>
    /// Initialize the device, but not forever. Initialize's task is left alone when the limit passes and its result is not
    /// read: on an incomplete task that blocks until it finishes, and its continuations resume on the calling thread - often
    /// the UI thread - so that block can deadlock the whole app. The same ten-second rule PCM Hammer's
    /// Vehicle.ResetConnection follows, and for the same reason: a defunct port can open and never answer.
    /// </summary>
    private async Task<InitializeOutcome> InitializeInTime(Device device)
    {
        Task<bool> initialize = device.Initialize();
        if (!await initialize.AwaitWithTimeout(this.InitializeTimeout))
        {
            return InitializeOutcome.TimedOut;
        }

        return initialize.Result ? InitializeOutcome.Ok : InitializeOutcome.Refused;
    }
}
