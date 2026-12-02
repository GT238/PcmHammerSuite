using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmHacking;
using PcmSuite.App.Services;

namespace PcmSuite.App.Pages.TroubleCodes;

/// <summary>
/// The Trouble codes page: reads and clears the PCM's stored, pending and permanent codes. It owns no interface of its
/// own - it uses the app's one connection and, if the Log page is running, borrows the bus for a few seconds rather than
/// stopping the session (the recording carries on). A page of its own rather than a corner of the Log page, because
/// reading codes is a check you come to on its own.
/// </summary>
public partial class TroubleCodesViewModel : ObservableObject
{
    private readonly AppLog log;
    private readonly ConnectionService connection;
    private readonly Func<LoggingController?> runningLogger;

    private DiagnosticCodeDefinitions? definitions;
    private bool hasCodes;

    public TroubleCodesViewModel(AppLog log, ConnectionService connection, Func<LoggingController?> runningLogger)
    {
        this.log = log;
        this.connection = connection;
        this.runningLogger = runningLogger;

        this.PromptYesNo = (title, message) => Task.FromResult(false);

        this.connection.Changed += this.OnConnectionChanged;
        this.OnConnectionChanged();
    }

    /// <summary>Asks the person a yes/no question (used before clearing codes). The page sets the dialog.</summary>
    public Func<string, string, Task<bool>> PromptYesNo { get; set; }

    /// <summary>The codes read from the PCM, one line each: name, kind, and description when there is one.</summary>
    public ObservableCollection<string> Codes { get; } = new();

    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    public partial bool Busy { get; set; }

    [ObservableProperty]
    public partial bool CanClearCodes { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Connect on the Vehicle page to read trouble codes.";

    partial void OnIsConnectedChanged(bool value) => this.RefreshReadyStates();

    partial void OnBusyChanged(bool value) => this.RefreshReadyStates();

    private void RefreshReadyStates()
    {
        this.CanClearCodes = this.IsConnected && !this.Busy && this.hasCodes;
    }

    [RelayCommand]
    private async Task ReadAsync()
    {
        if (!this.connection.IsConnected || this.Busy)
        {
            return;
        }

        this.Busy = true;
        LoggingController? logging = this.runningLogger();
        bool borrowed = false;
        try
        {
            // Reading codes must not fight a running logging loop: borrow the bus from it (the session and any recording
            // stay open) rather than stopping logging.
            if (logging != null)
            {
                borrowed = await logging.BorrowBusAsync(TimeSpan.FromSeconds(5));
                if (!borrowed)
                {
                    this.Status = "The logging loop did not yield the bus in time; try again in a moment.";
                    return;
                }
            }

            this.definitions ??= DiagnosticCodeDefinitions.Load(AppContext.BaseDirectory, this.log);
            IReadOnlyList<DiagnosticCode> codes =
                await this.connection.Vehicle!.ReadTroubleCodes(this.definitions, CancellationToken.None);

            this.Codes.Clear();
            foreach (DiagnosticCode code in codes)
            {
                string description = code.Description == null ? "" : " - " + code.Description;
                this.Codes.Add(code.Name + " (" + code.Kind + ")" + description);
            }

            this.hasCodes = codes.Count > 0;
            this.Status = codes.Count == 0 ? "No trouble codes." : codes.Count + " trouble codes.";
        }
        catch (Exception exception)
        {
            this.Status = "Reading trouble codes failed: " + exception.Message;
            this.log.AddDebugMessage(exception.ToString());
        }
        finally
        {
            if (borrowed)
            {
                logging?.ReturnBus();
            }

            this.Busy = false;
            this.RefreshReadyStates();
        }
    }

    [RelayCommand]
    private async Task ClearAsync()
    {
        if (!this.connection.IsConnected || this.Busy || !this.hasCodes)
        {
            return;
        }

        if (!await this.PromptYesNo("Clear trouble codes?", "This erases the stored codes from the PCM, including any nobody has written down yet."))
        {
            return;
        }

        this.Busy = true;
        LoggingController? logging = this.runningLogger();
        bool borrowed = false;
        try
        {
            if (logging != null)
            {
                borrowed = await logging.BorrowBusAsync(TimeSpan.FromSeconds(5));
                if (!borrowed)
                {
                    this.Status = "The logging loop did not yield the bus in time; try again in a moment.";
                    return;
                }
            }

            bool cleared = await this.connection.Vehicle!.ClearTroubleCodes(CancellationToken.None);
            if (cleared)
            {
                this.Codes.Clear();
                this.hasCodes = false;
                this.Status = "Trouble codes cleared.";
            }
            else
            {
                this.Status = "The PCM would not clear the codes.";
            }
        }
        catch (Exception exception)
        {
            this.Status = "Clearing trouble codes failed: " + exception.Message;
            this.log.AddDebugMessage(exception.ToString());
        }
        finally
        {
            if (borrowed)
            {
                logging?.ReturnBus();
            }

            this.Busy = false;
            this.RefreshReadyStates();
        }
    }

    private void OnConnectionChanged()
    {
        bool wasConnected = this.IsConnected;
        this.IsConnected = this.connection.IsConnected;

        if (!this.IsConnected)
        {
            // The codes belonged to the interface that has just gone; the next PCM has its own.
            this.Codes.Clear();
            this.hasCodes = false;
            this.Status = "Connect on the Vehicle page to read trouble codes.";
        }
        else if (!wasConnected)
        {
            this.Status = "Connected: read the trouble codes.";
        }

        this.RefreshReadyStates();
    }
}
