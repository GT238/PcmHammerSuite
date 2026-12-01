using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmHacking;
using PcmSuite.App.Services;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Log;

/// <summary>
/// The Log page: identify the PCM, pick parameters (or a profile), log them live with a strip chart, record to the open
/// project's logs folder, and read or clear trouble codes over a borrowed bus. The logging loop is PCM Hammer's
/// <see cref="LoggingController"/>, driven the way its own logger drives it. Logging runs for the whole app - switching
/// pages never stops it - and it is registered with the bus lease: a read, write or verify elsewhere pauses it and lets
/// it resume, and a write tells this page to rebuild, because the operating system may have changed.
/// </summary>
public partial class LogViewModel : ObservableObject
{
    private readonly AppLog log;
    private readonly ConnectionService connection;
    private readonly BusLease busLease;
    private readonly ProjectService projects;

    private LoggingController? controller;
    private uint osid;
    private ParameterDatabase? database;
    private DiagnosticCodeDefinitions? codeDefinitions;
    private bool stoppingLocally;
    private bool suppressReconfigure;                 // true while a profile is being applied in bulk
    private int unsupportedCount;                     // parameters this PCM refused in the open session
    private bool controllerFailed;
    private LoggingController? registeredController;    // what the bus lease currently knows about

    /// <summary>Palette for chart lines; cycled when there are more charted parameters than colours.</summary>
    private static readonly string[] ChartColours =
    {
        "#FFB000", "#38C7BE", "#7EA6FF", "#FF7A6B", "#9CDCFE", "#C586C0", "#89D185", "#DCDCAA",
    };

    public LogViewModel(AppLog log, ConnectionService connection, BusLease busLease, ProjectService projects)
    {
        this.log = log;
        this.connection = connection;
        this.busLease = busLease;
        this.projects = projects;

        this.PromptYesNo = (title, message) => Task.FromResult(false);

        this.connection.Changed += this.OnConnectionChanged;
        this.busLease.PcmMayHaveChanged += this.OnPcmMayHaveChanged;

        this.RefreshProfileList();
        this.OnConnectionChanged();
    }

    /// <summary>Asks the person a yes/no question (used before clearing trouble codes). The page sets the dialog.</summary>
    public Func<string, string, Task<bool>> PromptYesNo { get; set; }

    /// <summary>Runs an action on the UI thread; the page sets the Avalonia dispatcher, the tests leave it inline.</summary>
    public Func<Action, Task> UiInvoke { get; set; } = action => { action(); return Task.CompletedTask; };

    // ── State ─────────────────────────────────────────────────────

    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    public partial bool IsPrepared { get; set; }    // the PCM is identified and its parameters are listed

    [ObservableProperty]
    public partial bool IsLogging { get; set; }

    [ObservableProperty]
    public partial bool IsPaused { get; set; }      // paused because another page holds the bus

    [ObservableProperty]
    public partial bool IsRecording { get; set; }

    [ObservableProperty]
    public partial bool Busy { get; set; }

    [ObservableProperty]
    public partial bool PrepareReady { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Connect on the Vehicle page: this page prepares itself when the interface connects.";

    [ObservableProperty]
    public partial string OsidText { get; set; } = string.Empty;

    partial void OnBusyChanged(bool value) => this.RefreshReadyStates();

    partial void OnIsConnectedChanged(bool value) => this.RefreshReadyStates();

    partial void OnIsLoggingChanged(bool value) => this.RefreshReadyStates();

    partial void OnIsPreparedChanged(bool value) => this.RefreshReadyStates();

    private void RefreshReadyStates()
    {
        // Buttons bind to these; computed in one place from the state above.
        this.PrepareReady = this.IsConnected && !this.Busy && !this.IsLogging && !this.IsPrepared;
    }

    // ── Parameters ────────────────────────────────────────────────

    public System.Collections.ObjectModel.ObservableCollection<ParameterRow> ParameterRows { get; } = new();

    /// <summary>The rows the list shows: ParameterRows filtered by the search box.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ParameterRow> VisibleRows { get; } = new();

    /// <summary>The ticked rows, in list order: what the Live values pane shows.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ParameterRow> LiveRows { get; } = new();

    [ObservableProperty]
    public partial string FilterText { get; set; } = string.Empty;

    partial void OnFilterTextChanged(string value) => this.ApplyFilter();

    private void ApplyFilter()
    {
        // The list binds to the filtered set: hiding rows inside their containers leaves gaps behind.
        this.VisibleRows.Clear();
        foreach (ParameterRow row in this.ParameterRows)
        {
            if (this.FilterText.Length == 0 ||
                row.Name.Contains(this.FilterText, StringComparison.OrdinalIgnoreCase) ||
                row.Id.Contains(this.FilterText, StringComparison.OrdinalIgnoreCase))
            {
                this.VisibleRows.Add(row);
            }
        }
    }

    /// <summary>Rebuild the Live values pane from the ticked rows.</summary>
    private void RefreshLiveRows()
    {
        this.LiveRows.Clear();
        foreach (ParameterRow row in this.ParameterRows)
        {
            if (row.Enabled)
            {
                this.LiveRows.Add(row);
            }
        }
    }

    /// <summary>The log columns for the enabled rows - what Start logs.</summary>
    internal List<LogColumn> BuildColumns()
    {
        List<LogColumn> columns = new List<LogColumn>();
        foreach (ParameterRow row in this.ParameterRows)
        {
            if (!row.Enabled)
            {
                continue;
            }

            LogColumn? column = row.ToColumn();
            if (column != null)
            {
                columns.Add(column);
            }
        }

        return columns;
    }

    // ── Chart ─────────────────────────────────────────────────────

    /// <summary>The charted series: one per logged parameter, sliding over the last two minutes.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> ChartedSeries { get; set; } = Array.Empty<ChartSeries>();

    private Dictionary<string, ChartSeries> seriesByParameterId = new Dictionary<string, ChartSeries>();

    // Traces the person has hidden from the chart. Only the drawing is affected: a hidden trace stays ticked, is still
    // logged (and so still in the recording), and keeps its readings.
    private readonly HashSet<string> hiddenTraces = new HashSet<string>();

    private void RebuildChartSeries()
    {
        // The chart traces every ticked parameter. It deliberately ignores ParameterRow.Zoom: that flag is PCM Hammer's
        // big-readout marker, carried through profiles, and has nothing to do with which traces are drawn.
        List<ChartSeries> series = new List<ChartSeries>();
        this.seriesByParameterId = new Dictionary<string, ChartSeries>();
        int charted = 0;
        foreach (ParameterRow row in this.ParameterRows)
        {
            if (!row.Enabled)
            {
                continue;
            }

            ChartSeries one = new ChartSeries(
                row.Id,
                row.Name,
                ChartColours[charted % ChartColours.Length],
                windowSeconds: 120);
            one.Visible = !this.hiddenTraces.Contains(row.Id);
            series.Add(one);
            this.seriesByParameterId[row.Id] = one;
            charted++;
        }

        this.ChartedSeries = series;
    }

    /// <summary>
    /// Show or hide one trace. This is the chart's own menu, so hiding a trace never stops it being logged or recorded -
    /// the trace keeps its points and returns with its history when shown again.
    /// </summary>
    public void SetTraceVisible(string parameterId, bool visible)
    {
        if (visible)
        {
            this.hiddenTraces.Remove(parameterId);
        }
        else
        {
            this.hiddenTraces.Add(parameterId);
        }

        foreach (ChartSeries one in this.ChartedSeries)
        {
            if (one.ParameterId == parameterId)
            {
                one.Visible = visible;
            }
        }

        this.ChartUpdated?.Invoke();
    }

    /// <summary>Blank every reading: a new session (or a new parameter set) starts from no values rather than the last.</summary>
    private void ClearValues()
    {
        foreach (ParameterRow row in this.ParameterRows)
        {
            row.Value = "--";
        }
    }

    // ── Profiles ──────────────────────────────────────────────────

    public System.Collections.ObjectModel.ObservableCollection<LogProfileInfo> Profiles { get; } = new();

    [ObservableProperty]
    public partial LogProfileInfo? SelectedProfile { get; set; }

    [ObservableProperty]
    public partial string SaveProfileName { get; set; } = string.Empty;

    // ── Trouble codes ─────────────────────────────────────────────

    public System.Collections.ObjectModel.ObservableCollection<string> TroubleCodes { get; } = new();

    [ObservableProperty]
    public partial string TroubleCodeStatus { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanClearCodes { get; set; }

    // ── Identify the PCM and load its parameters ──────────────────

    /// <summary>
    /// Identify the PCM and list its parameters. Runs by itself when the interface connects (the Vehicle page's connect
    /// has usually already asked the PCM for its operating system, so this is then just the parameter list, with no bus
    /// exchange); the button stays as an identify-again for when the PCM changed underneath the app.
    /// </summary>
    [RelayCommand]
    private async Task PrepareAsync()
    {
        if (this.Busy || !this.connection.IsConnected || this.IsLogging)
        {
            return;
        }

        this.Busy = true;
        try
        {
            // The Vehicle page's connect normally asked the PCM for its operating system already: use that answer, and
            // load the parameter list without touching the bus at all.
            if (this.connection.OperatingSystemId is { } known)
            {
                await this.PrepareFromAsync(known);
                return;
            }

            // Not known (a connection made without a details read): identify the PCM over VPW, and if the shared
            // interface has been left in a strange state, reset it and ask again (what PCM Hammer's own logger does
            // with a host-supplied interface).
            using (IDisposable lease = await this.busLease.AcquireAsync("identify the PCM", mayChangePcm: false))
            {
                uint? osid = await this.IdentifyPcmAsync();
                if (osid == null)
                {
                    this.Status = "Connected, but the PCM did not identify itself. Try Re-initialize on the Vehicle page.";
                    return;
                }

                await this.PrepareFromAsync(osid.Value);
            }
        }
        catch (Exception exception)
        {
            this.Status = "Preparing the logger failed: " + exception.Message;
            this.log.AddDebugMessage(exception.ToString());
        }
        finally
        {
            this.Busy = false;
        }
    }

    /// <summary>Build the parameter list for a known operating system. The bus protocol still moves to VPW: that is an
    /// interface setting, not an exchange with the PCM, so no lease is needed.</summary>
    private async Task PrepareFromAsync(uint osid)
    {
        await this.connection.SetProtocol(BusProtocol.VPW);

        this.osid = osid;
        this.OsidText = "Operating system " + this.osid;

        // The parameter database is loaded once per page instance: LoadDatabase re-adds every parameter, and a second
        // prepare ("Identify the PCM again") must not duplicate the list.
        if (this.database == null)
        {
            this.database = new ParameterDatabase(AppContext.BaseDirectory);
            this.database.LoadDatabase();
        }

        List<Parameter> supported = this.database.ListParametersBySupportedOs(this.osid).OrderBy(p => p.Name).ToList();
        this.ParameterRows.Clear();
        foreach (Parameter parameter in supported)
        {
            this.ParameterRows.Add(this.CreateRow(parameter));
        }

        this.ApplyFilter();
        this.LoadDefaultProfile();
        this.IsPrepared = true;
        this.Status = "Found " + supported.Count + " parameters for operating system " + this.osid +
                      ". Tick some (or take a profile) and press Start.";
    }

    /// <summary>A parameter row, wired so ticking it (or its chart box) while logging updates the running session.</summary>
    private ParameterRow CreateRow(Parameter parameter)
    {
        ParameterRow row = new ParameterRow(parameter);
        row.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(ParameterRow.Enabled))
            {
                if (!this.suppressReconfigure)
                {
                    this.RefreshLiveRows();
                    this.RebuildChartSeries();
                }

                this.ReconfigureIfLogging();
            }
        };

        return row;
    }

    /// <summary>Ask the PCM for its operating system, re-initializing the shared interface once if it will not answer.</summary>
    /// <remarks>Caller holds a bus lease.</remarks>
    private async Task<uint?> IdentifyPcmAsync()
    {
        // Spelled out because the Pages namespace chain contains the Vehicle page's namespace.
        PcmHacking.Vehicle? vehicle = this.connection.Vehicle;
        if (vehicle == null)
        {
            return null;
        }

        await this.connection.SetProtocol(BusProtocol.VPW);    // the logger logs over VPW; another screen may have left CAN
        Response<uint> os = await vehicle.QueryOperatingSystemId(CancellationToken.None);
        if (os.Status == ResponseStatus.Success)
        {
            return os.Value;
        }

        this.log.AddUserMessage("The PCM did not answer; re-initializing the interface and trying again...");
        if (!await this.connection.ReinitializeAsync())
        {
            return null;
        }

        await this.connection.SetProtocol(BusProtocol.VPW);
        os = await this.connection.Vehicle!.QueryOperatingSystemId(CancellationToken.None);
        return os.Status == ResponseStatus.Success ? os.Value : null;
    }

    // ── Profiles ──────────────────────────────────────────────────

    [RelayCommand]
    private void RefreshProfiles() => this.RefreshProfileList();

    private void RefreshProfileList()
    {
        LogProfileCatalog.Seed(AppContext.BaseDirectory, LogProfileCatalog.SharedFolder);
        this.Profiles.Clear();
        foreach (LogProfileInfo profile in LogProfileCatalog.Load(LogProfileCatalog.SharedFolder))
        {
            this.Profiles.Add(profile);
        }
    }

    /// <summary>Apply the chosen shared profile to the parameter rows (enabled, units, zoom).</summary>
    [RelayCommand]
    private void ApplyProfile()
    {
        if (this.SelectedProfile == null || !this.IsPrepared)
        {
            return;
        }

        try
        {
            LogProfileReader reader = new LogProfileReader(this.database!, this.osid, this.log);
            LogProfile profile = reader.Read(this.SelectedProfile.Path);
            this.ApplyProfileToRows(profile);
            this.Status = "Profile '" + this.SelectedProfile.Name + "' applied: " +
                          (this.IsLogging
                              ? "the logging session is moving to " + this.BuildColumns().Count + " parameters."
                              : this.BuildColumns().Count + " parameters ticked. Press Start.");
        }
        catch (Exception exception)
        {
            this.Status = "Could not read the profile: " + exception.Message;
        }
    }

    /// <summary>Save the current selection into the shared profiles folder, where the Tuner sees it too.</summary>
    [RelayCommand]
    private void SaveProfile()
    {
        if (!this.IsPrepared)
        {
            return;
        }

        List<LogColumn> columns = this.BuildColumns();
        if (columns.Count == 0)
        {
            this.Status = "Tick some parameters before saving a profile.";
            return;
        }

        string name = this.SaveProfileName.Trim();
        if (name.Length == 0)
        {
            this.Status = "Give the profile a name first.";
            return;
        }

        LogProfile profile = new LogProfile();
        foreach (LogColumn column in columns)
        {
            profile.AddColumn(column);
        }

        string path = Path.Combine(LogProfileCatalog.SharedFolder, ProjectInfo.SafeFolderName(name) + ".LogProfile");
        LogProfileWriter.Write(profile, path);
        this.RefreshProfileList();
        this.Status = "Profile saved as '" + Path.GetFileName(path) + "'.";
    }

    /// <summary>Load the bundled Overview profile, so a sensible set is ticked before the first Start.</summary>
    private void LoadDefaultProfile()
    {
        string defaultPath = Path.Combine(LogProfileCatalog.SharedFolder, "Overview.LogProfile");
        if (!File.Exists(defaultPath))
        {
            return;
        }

        try
        {
            LogProfileReader reader = new LogProfileReader(this.database!, this.osid, this.log);
            this.ApplyProfileToRows(reader.Read(defaultPath));
            this.log.AddUserMessage("Loaded the default Overview profile.");
        }
        catch (Exception exception)
        {
            // A missing or unreadable default is not fatal: the parameters are all there to tick by hand.
            this.log.AddDebugMessage("Default profile not loaded: " + exception);
        }
    }

    private void ApplyProfileToRows(LogProfile profile)
    {
        // A profile is a set, not an addition: take off whatever was ticked before (the default Overview was ticked at
        // prepare), or the profile's parameters land on top of it and Start logs more than the profile has.
        this.suppressReconfigure = true;
        try
        {
            foreach (ParameterRow row in this.ParameterRows)
            {
                row.Enabled = false;
                row.Zoom = false;
            }

            foreach (LogColumn column in profile.Columns)
            {
                ParameterRow? row = this.ParameterRows.FirstOrDefault(r => r.Id == column.Parameter.Id);
                if (row == null)
                {
                    continue;
                }

                row.Enabled = true;
                row.Zoom = column.Zoom;
                if (row.UnitOptions.Contains(column.Conversion.Units))
                {
                    row.SelectedUnit = column.Conversion.Units;
                }
            }
        }
        finally
        {
            this.suppressReconfigure = false;
        }

        this.RefreshLiveRows();
        this.ClearValues();
        this.RebuildChartSeries();
        this.ReconfigureIfLogging();
        this.RefreshReadyStates();
    }

    /// <summary>
    /// When logging, push the current selection to the running loop so it reopens the session with the new columns
    /// (as PCM Hammer's own logger does) instead of needing a Stop and Start.
    /// </summary>
    private void ReconfigureIfLogging()
    {
        if (this.suppressReconfigure || !this.IsLogging || this.controller == null || !this.controller.IsRunning)
        {
            return;
        }

        List<LogColumn> columns = this.BuildColumns();
        if (columns.Count == 0)
        {
            // Nothing ticked: leave the running session alone rather than reopen it with no columns.
            return;
        }

        this.controller.Reconfigure(columns);
        this.RegisterWithBusLease(this.controller, columns);
        this.Status = "Updating logged parameters (" + columns.Count + ")...";
    }

    // ── Start, stop, record ───────────────────────────────────────

    [RelayCommand]
    private void Start()
    {
        if (!this.IsPrepared || this.IsLogging || this.connection.Vehicle == null)
        {
            return;
        }

        List<LogColumn> columns = this.BuildColumns();
        if (columns.Count == 0)
        {
            this.Status = "Tick some parameters (or take a profile) before starting.";
            return;
        }

        this.ClearValues();
        this.RebuildChartSeries();
        this.unsupportedCount = 0;

        LoggingController controller = new LoggingController(this.connection.Vehicle, this.osid, this.log);
        controller.RowAvailable += this.OnRowAvailable;
        controller.Stopped += this.OnControllerStopped;
        controller.Failed += this.OnControllerFailed;
        controller.UnsupportedParametersReported += parameters => _ = this.UiInvoke(() =>
        {
            this.unsupportedCount = parameters.Count;
        });
        controller.Reconfigured += count => _ = this.UiInvoke(() =>
        {
            // The session has reopened with the new set: say how many are actually being logged.
            this.Status = "Logging " + count + " parameters." + this.UnsupportedNote();
            this.unsupportedCount = 0;
        });
        controller.Started += () => _ = this.UiInvoke(() =>
        {
            this.Status = "Logging " + this.BuildColumns().Count + " parameters." + this.UnsupportedNote();
            this.unsupportedCount = 0;
        });
        controller.RecordingStarted += path => _ = this.UiInvoke(() =>
        {
            this.IsRecording = true;
            this.Status = "Recording to " + path;
        });
        controller.RecordingStopped += rows => _ = this.UiInvoke(() =>
        {
            this.IsRecording = false;
            this.Status = "Recording stopped - " + rows + " rows saved to the project.";
        });

        this.controller = controller;
        this.RegisterWithBusLease(controller, columns);
        controller.Start(columns);
        this.IsLogging = true;
        this.IsPaused = false;
        this.Status = "Logging " + columns.Count + " parameters...";
    }

    /// <summary>Says which parameters the PCM refused, for the status line after a session opens.</summary>
    private string UnsupportedNote() => this.unsupportedCount == 0
        ? string.Empty
        : " " + this.unsupportedCount + " not supported by this PCM " +
          (this.unsupportedCount == 1 ? "was" : "were") + " left out.";

    [RelayCommand]
    private async Task StopAsync()
    {
        if (this.controller == null || !this.IsLogging)
        {
            return;
        }

        this.stoppingLocally = true;
        try
        {
            await this.controller.StopAsync();
        }
        finally
        {
            this.stoppingLocally = false;
        }
    }

    [RelayCommand]
    private async Task RecordAsync()
    {
        if (this.controller == null || !this.IsLogging)
        {
            this.Status = "Start logging before recording.";
            return;
        }

        if (this.controller.IsRecording)
        {
            this.controller.StopRecording();
            return;
        }

        if (this.projects.Project is not { } project)
        {
            this.Status = "Open a project on the Vehicle page first: recordings go into its logs folder.";
            return;
        }

        try
        {
            Directory.CreateDirectory(project.LogsFolder);
            string path = Path.Combine(project.LogsFolder, "PcmLog_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
            await this.controller.StartRecordingAsync(path);
        }
        catch (Exception exception)
        {
            this.Status = "Could not start recording: " + exception.Message;
        }
    }

    /// <summary>Raised (on the UI thread) after new chart points arrived; the view invalidates its chart.</summary>
    public event Action? ChartUpdated;

    private void OnRowAvailable(IReadOnlyList<LogRowElement> row)
    {
        // Fired on the controller's background thread; the bound values change on the UI thread.
        _ = this.UiInvoke(() =>
        {
            DateTime now = DateTime.Now;
            foreach (LogRowElement element in row)
            {
                ParameterRow? parameterRow = this.ParameterRows.FirstOrDefault(r => r.Id == element.ParameterId);
                if (parameterRow == null)
                {
                    continue;
                }

                parameterRow.Value = element.ValueAsString;
                if (this.seriesByParameterId.TryGetValue(element.ParameterId, out ChartSeries? series))
                {
                    series.Push(now, element.ValueAsNumber);
                }
            }

            this.ChartUpdated?.Invoke();
        });
    }

    private void OnControllerStopped()
    {
        _ = this.UiInvoke(() =>
        {
            // A session that could not open fires Failed and then Stopped; Failed already told the person why.
            if (this.controllerFailed)
            {
                this.controllerFailed = false;
                this.IsLogging = false;
                this.IsRecording = false;
                this.ForgetBusLeaseRegistration();
                return;
            }

            this.IsLogging = false;
            this.IsRecording = false;
            this.ForgetBusLeaseRegistration();
            if (this.stoppingLocally)
            {
                this.Status = "Stopped.";
            }
            else
            {
                // Somebody else needed the bus (a read or write on another page): the lease machinery stopped the loop.
                this.IsPaused = true;
                this.Status = "Logging paused while another page uses the interface; it resumes when that finishes.";
            }
        });
    }

    private void OnControllerFailed(Exception exception)
    {
        _ = this.UiInvoke(() =>
        {
            this.controllerFailed = true;
            this.IsLogging = false;
            this.IsRecording = false;
            this.ForgetBusLeaseRegistration();
            this.Status = "Logging failed: " + exception.Message;
        });
    }

    // ── The bus lease: paused by other pages, rebuilt after a write ──

    private void RegisterWithBusLease(LoggingController controller, IReadOnlyList<LogColumn> columns)
    {
        this.registeredController = controller;
        this.busLease.SetLogging(controller, columns);
    }

    private void ForgetBusLeaseRegistration()
    {
        if (this.registeredController != null)
        {
            this.registeredController = null;
            this.busLease.SetLogging(null, null);
        }
    }

    private void OnPcmMayHaveChanged(bool wasLogging)
    {
        // A write's lease has been handed back: the loop was stopped for it and the operating system may have changed.
        // Re-identify and rebuild the parameter list; if logging was running, start it again on the new parameters.
        _ = this.RebuildAfterWriteAsync(wasLogging);
    }

    private async Task RebuildAfterWriteAsync(bool wasLogging)
    {
        this.IsLogging = false;
        this.IsRecording = false;
        this.controller = null;
        this.ForgetBusLeaseRegistration();
        this.IsPaused = false;

        if (!this.IsPrepared || !this.connection.IsConnected)
        {
            return;
        }

        try
        {
            using (IDisposable lease = await this.busLease.AcquireAsync("rebuild logging", mayChangePcm: false))
            {
                uint? osid = await this.IdentifyPcmAsync();
                if (osid == null)
                {
                    this.Status = "The PCM did not answer after the write; press Identify on the Log page to rebuild.";
                    return;
                }

                bool operatingSystemChanged = osid.Value != this.osid;
                this.osid = osid.Value;
                this.OsidText = "Operating system " + this.osid;

                List<Parameter> supported = this.database!.ListParametersBySupportedOs(this.osid).OrderBy(p => p.Name).ToList();
                this.ParameterRows.Clear();
                foreach (Parameter parameter in supported)
                {
                    this.ParameterRows.Add(this.CreateRow(parameter));
                }

                this.ApplyFilter();
                this.LoadDefaultProfile();
                this.RebuildChartSeries();

                if (!wasLogging)
                {
                    this.Status = "Rebuilt the parameter list after the write (operating system " + this.osid + ").";
                    return;
                }

                List<LogColumn> columns = this.BuildColumns();
                if (columns.Count == 0)
                {
                    this.Status = "The write changed the operating system, and no parameters are ticked for it. Tick some and press Start.";
                    return;
                }

                LoggingController controller = new LoggingController(this.connection.Vehicle!, this.osid, this.log);
                controller.RowAvailable += this.OnRowAvailable;
                controller.Stopped += this.OnControllerStopped;
                controller.Failed += this.OnControllerFailed;
                this.controller = controller;
                this.RegisterWithBusLease(controller, columns);
                controller.Start(columns);
                this.IsLogging = true;
                this.Status = "Logging resumed on operating system " + this.osid + ".";
            }
        }
        catch (Exception exception)
        {
            this.Status = "Rebuilding after the write failed: " + exception.Message;
            this.log.AddDebugMessage(exception.ToString());
        }
    }

    // ── Trouble codes ─────────────────────────────────────────────

    [RelayCommand]
    private async Task ReadTroubleCodesAsync()
    {
        if (!this.connection.IsConnected || this.Busy)
        {
            return;
        }

        this.Busy = true;
        bool borrowed = false;
        try
        {
            // Reading codes must not fight a running logging loop: borrow the bus from it (the session and any
            // recording stay open) rather than stopping logging.
            if (this.controller is { } logging && logging.IsRunning)
            {
                borrowed = await logging.BorrowBusAsync(TimeSpan.FromSeconds(5));
                if (!borrowed)
                {
                    this.Status = "The logging loop did not yield the bus in time; try again in a moment.";
                    return;
                }
            }

            this.codeDefinitions ??= DiagnosticCodeDefinitions.Load(AppContext.BaseDirectory, this.log);
            IReadOnlyList<DiagnosticCode> codes =
                await this.connection.Vehicle!.ReadTroubleCodes(this.codeDefinitions, CancellationToken.None);

            this.TroubleCodes.Clear();
            foreach (DiagnosticCode code in codes)
            {
                string description = code.Description == null ? "" : " - " + code.Description;
                this.TroubleCodes.Add(code.Name + " (" + code.Kind + ")" + description);
            }

            this.TroubleCodeStatus = codes.Count == 0 ? "No trouble codes." : codes.Count + " trouble codes.";
            this.CanClearCodes = codes.Count > 0;
            this.Status = this.TroubleCodeStatus;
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
                this.controller?.ReturnBus();
            }

            this.Busy = false;
        }
    }

    [RelayCommand]
    private async Task ClearTroubleCodesAsync()
    {
        if (!this.connection.IsConnected || this.Busy || !this.CanClearCodes)
        {
            return;
        }

        if (!await this.PromptYesNo("Clear trouble codes?", "This erases the stored codes from the PCM, including any nobody has written down yet."))
        {
            return;
        }

        this.Busy = true;
        bool borrowed = false;
        try
        {
            if (this.controller is { } logging && logging.IsRunning)
            {
                borrowed = await logging.BorrowBusAsync(TimeSpan.FromSeconds(5));
                if (!borrowed)
                {
                    this.Status = "The logging loop did not yield the bus in time; try again in a moment.";
                    return;
                }
            }

            bool cleared = await this.connection.Vehicle!.ClearTroubleCodes(CancellationToken.None);
            this.Status = cleared ? "Trouble codes cleared." : "The PCM would not clear the codes.";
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
                this.controller?.ReturnBus();
            }

            this.Busy = false;
        }
    }

    // ── Following the connection ──────────────────────────────────

    private void OnConnectionChanged()
    {
        this.IsConnected = this.connection.IsConnected;
        if (!this.IsConnected)
        {
            // The interface is gone: any logging on it died with it, and there is nothing to resume.
            this.IsLogging = false;
            this.IsPaused = false;
            this.IsRecording = false;
            this.IsPrepared = false;
            this.controller = null;
            this.ForgetBusLeaseRegistration();
            this.RefreshReadyStates();
            return;
        }

        this.RefreshReadyStates();

        // A fresh connection: have the parameter list ready before the person reaches this page. The Vehicle page's
        // connect usually asked the PCM for its operating system already, so this is quick.
        if (!this.IsPrepared)
        {
            _ = this.PrepareCommand.ExecuteAsync(null);
        }
    }
}
