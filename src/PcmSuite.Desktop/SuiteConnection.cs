using Avalonia.Controls;
using PcmHacking;
using PCMHammerAvalonia.Services;
using PCMHammerAvalonia.Views.DialogBoxes;

namespace PcmSuite;

/// <summary>
/// The suite's one connection to the vehicle interface. It is chosen and opened once, with PCM Hammer's own device picker (which
/// remembers the last device in PCM Hammer's settings), and handed to the Flash and Logger screens through their HostDevice
/// hooks: they use it, and let it go without closing it. Only the suite closes it. One screen at a time talks through it; the
/// shell makes sure of that when tabs change.
/// </summary>
public sealed class SuiteConnection
{
    private readonly Window owner;
    private readonly Action<string> report;

    public SuiteConnection(Window owner, Action<string> report)
    {
        this.owner = owner;
        this.report = report;
    }

    /// <summary>The open interface, or null.</summary>
    public Device? Device { get; private set; }

    /// <summary>The 4x read/write setting chosen with the device.</summary>
    public bool Enable4x { get; private set; }

    /// <summary>Raised when the interface is connected or disconnected.</summary>
    public event Action? Changed;

    /// <summary>What to show in the connection bar.</summary>
    public string Description => this.Device == null
        ? "Not connected"
        : this.Device.GetDeviceType() + (this.Enable4x ? " (4x enabled)" : string.Empty);

    /// <summary>
    /// For the screens' HostDevice hooks: the open interface, or, when there is none, the device picker first (null if the user
    /// cancels it).
    /// </summary>
    public async Task<(Device Device, bool Enable4x)?> ProvideAsync()
    {
        if (this.Device == null && !await this.ConnectAsync())
        {
            return null;
        }

        return (this.Device!, this.Enable4x);
    }

    /// <summary>Pick and open an interface with PCM Hammer's device picker. False if the user cancels or nothing opens.</summary>
    public async Task<bool> ConnectAsync()
    {
        if (this.Device != null)
        {
            return true;
        }

        DevicePickerDialogBox picker = new(new ReportingLogger(this.report), new SettingsService());
        bool? accepted = await picker.ShowDialog<bool?>(this.owner);
        if (accepted != true || picker.SelectedDevice == null)
        {
            return false;
        }

        this.Device = picker.SelectedDevice;
        this.Enable4x = picker.Enable4xReadWrite;
        this.Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Start the open interface again without choosing it again (for example after it stopped answering). The shell first makes sure
    /// no screen is using it. False if it does not come back; it stays open either way.
    /// </summary>
    public async Task<bool> ReinitializeAsync()
    {
        if (this.Device == null)
        {
            return false;
        }

        bool ok = await this.Device.Initialize();
        this.Changed?.Invoke();
        return ok;
    }

    /// <summary>Close the interface. The shell first makes sure no screen is still using it.</summary>
    public void Disconnect()
    {
        if (this.Device == null)
        {
            return;
        }

        try
        {
            this.Device.Dispose();
        }
        catch
        {
            // Best effort: the port is being released regardless.
        }

        this.Device = null;
        this.Changed?.Invoke();
    }

    /// <summary>The device picker's messages, shown in the suite's status bar (debug detail is dropped).</summary>
    private sealed class ReportingLogger(Action<string> report) : ILogger
    {
        public void AddUserMessage(string message) => report(message);

        public void AddDebugMessage(string message)
        {
        }

        public void StatusUpdateActivity(string activity)
        {
        }

        public void StatusUpdateTimeRemaining(string remaining)
        {
        }

        public void StatusUpdatePercentDone(string percent)
        {
        }

        public void StatusUpdateRetryCount(string retries)
        {
        }

        public void StatusUpdateProgressBar(double completed, bool visible)
        {
        }

        public void StatusUpdateKbps(string kbps)
        {
        }

        public void StatusUpdateReset()
        {
        }

        public void StatusUpdateReset(string unused)
        {
        }
    }
}
