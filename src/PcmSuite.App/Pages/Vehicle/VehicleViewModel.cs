using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmHacking;
using PcmSuite.App.Services;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Vehicle;

/// <summary>A BIN in the open project: a saved tune (edits) or a read, for the Vehicle page's tune-file picker.</summary>
public sealed record TunableBin(string Path, string Folder)
{
    public string Name => System.IO.Path.GetFileName(this.Path);
    public string FolderName => this.Folder;
}

/// <summary>An XDF the Tune page could use, shown in the picker by its file name.</summary>
public sealed record TunableXdf(string Path)
{
    public string Name => System.IO.Path.GetFileName(this.Path);
}

/// <summary>
/// The Vehicle page: connect the interface once, see the PCM it finds, and put a project around it. Connect uses the
/// remembered interface when there is one and asks (the app's own picker) when there is not; the details come from the
/// PCM's own Query methods, exactly the set PCM Hammer reads. Disconnect and re-initialize go through the bus lease, so
/// logging never runs on an interface that is closing or being reset.
/// </summary>
public partial class VehicleViewModel : ObservableObject
{
    private readonly AppLog log;
    private readonly ConnectionService connection;
    private readonly BusLease busLease;
    private readonly ProjectService projects;

    /// <summary>Shown when a query was not answered, so the page says so instead of leaving a stale value.</summary>
    private const string NotReported = "(not reported)";

    public VehicleViewModel(AppLog log, ConnectionService connection, BusLease busLease, ProjectService projects)
    {
        this.log = log;
        this.connection = connection;
        this.busLease = busLease;
        this.projects = projects;

        // The services change on the thread that changed them; in the app that is always the UI thread, because it is the
        // page's own commands doing the connecting and opening.
        this.connection.Changed += this.OnConnectionChanged;
        this.projects.Changed += this.OnProjectsChanged;

        this.SaveChoice = this.connection.SaveSelectionToSettings;
        this.OnConnectionChanged();
        this.RefreshProjects();
        this.RefreshTunableFiles();
    }

    /// <summary>
    /// Opens the app's device picker; null result means the person cancelled. The page sets this (a window needs a
    /// TopLevel); the tests set their own, so the connect flow is tested without a window.
    /// </summary>
    public Func<Task<(DeviceSelection Selection, bool Enable4x)?>>? PickDevice { get; set; }

    /// <summary>Opens a folder chooser for the projects folder. Set by the page, as PickDevice is.</summary>
    public Func<Task<string?>>? PickFolder { get; set; }

    /// <summary>
    /// Saves the interface choice for the next start. A seam for the tests, which must not write the per-user
    /// configuration: they replace it and count the calls instead.
    /// </summary>
    internal Action SaveChoice { get; set; }

    // ── Connection ────────────────────────────────────────────────

    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    public partial string ConnectionText { get; set; } = "Not connected";

    [ObservableProperty]
    public partial bool Busy { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Connect an interface to begin.";

    // Section expansion. The vehicle details start collapsed (they are all "(not read yet)"), open themselves once read,
    // and collapse again when the vehicle goes away; the new-project form stays out of the way until wanted.
    [ObservableProperty]
    public partial bool VehicleDetailsExpanded { get; set; }

    [ObservableProperty]
    public partial string VehicleDetailsHeaderText { get; set; } = "This vehicle's PCM — not read yet";

    [ObservableProperty]
    public partial string ProjectHeaderText { get; set; } = "Project — none";

    [ObservableProperty]
    public partial bool NewProjectExpanded { get; set; }

    // The BIN (and XDF) the Tune page works on: starts collapsed, out of the way until wanted.
    [ObservableProperty]
    public partial bool TuneBinExpanded { get; set; }

    // Editing the open project's details: the form is loaded from the project when it opens, and saved back on demand.
    // The folder keeps its name; Name is the project's display name, as in the Tuner.
    [ObservableProperty]
    public partial bool EditDetailsExpanded { get; set; }

    [ObservableProperty]
    public partial bool HasOpenProject { get; set; }

    [ObservableProperty]
    public partial string EditName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditYear { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditMake { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditModel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditEngine { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditVin { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditNotes { get; set; } = string.Empty;

    partial void OnEditDetailsExpandedChanged(bool value)
    {
        if (value)
        {
            this.LoadEditFields();
        }
    }

    private void LoadEditFields()
    {
        if (this.projects.Project is not { } project)
        {
            return;
        }

        this.EditName = project.Name;
        this.EditYear = project.Year;
        this.EditMake = project.Make;
        this.EditModel = project.Model;
        this.EditEngine = project.Engine;
        this.EditVin = project.Vin;
        this.EditNotes = project.Notes;
    }

    /// <summary>Write the edited details back to the open project (project.json on disk included).</summary>
    [RelayCommand]
    private void SaveProjectDetails()
    {
        if (this.Busy)
        {
            return;
        }

        if (this.projects.Project is not { } project)
        {
            this.Status = "No project is open.";
            return;
        }

        string name = this.EditName.Trim();
        if (name.Length == 0)
        {
            this.Status = "The project still needs a name.";
            return;
        }

        project.Name = name;
        project.Year = this.EditYear.Trim();
        project.Make = this.EditMake.Trim();
        project.Model = this.EditModel.Trim();
        project.Engine = this.EditEngine.Trim();
        project.Vin = this.EditVin.Trim();
        project.Notes = this.EditNotes;
        project.Save();

        this.RefreshProjects();
        this.Status = "Details of '" + project.DisplayName + "' saved. (The project folder keeps its name.)";
    }

    // ── What the PCM says it is ───────────────────────────────────

    [ObservableProperty]
    public partial string PcmType { get; set; } = "(not read yet)";

    [ObservableProperty]
    public partial string Osid { get; set; } = "(not read yet)";

    [ObservableProperty]
    public partial string Vin { get; set; } = "(not read yet)";

    [ObservableProperty]
    public partial string CalibrationId { get; set; } = "(not read yet)";

    [ObservableProperty]
    public partial string HardwareId { get; set; } = "(not read yet)";

    [ObservableProperty]
    public partial string Serial { get; set; } = "(not read yet)";

    [ObservableProperty]
    public partial string Bcc { get; set; } = "(not read yet)";

    [ObservableProperty]
    public partial string Mec { get; set; } = "(not read yet)";

    [ObservableProperty]
    public partial string Voltage { get; set; } = "(not read yet)";

    // ── Project ───────────────────────────────────────────────────

    public System.Collections.ObjectModel.ObservableCollection<ProjectInfo> Projects { get; } = new();

    /// <summary>The BINs in the open project (its saved tunes and reads): what the Tune page can work on.</summary>
    public System.Collections.ObjectModel.ObservableCollection<TunableBin> TunableBins { get; } = new();

    /// <summary>The XDFs in the project folder and the shared library, for when auto-detect is not wanted.</summary>
    public System.Collections.ObjectModel.ObservableCollection<TunableXdf> TunableXdfs { get; } = new();

    [ObservableProperty]
    public partial TunableXdf? SelectedTunableXdf { get; set; }

    [ObservableProperty]
    public partial string TuneStateText { get; set; } = "No BIN is open for tuning yet.";

    /// <summary>Opens a BIN for tuning. MainWindow wires this to the Tune page's engine (the Tune page itself never
    /// opens files); the tests set their own and count the calls.</summary>
    public Func<string, Task>? OpenBinRequested { get; set; }

    /// <summary>Opens an XDF against the BIN that is open for tuning, in place of the auto-detected one.</summary>
    public Func<string, Task>? OpenXdfRequested { get; set; }

    /// <summary>Re-read the project's BINs and XDFs. The page calls this when it is shown, because files change while
    /// other pages are up (a read lands in reads, a save in edits).</summary>
    public void RefreshTunableFiles()
    {
        this.TunableBins.Clear();
        this.TunableXdfs.Clear();
        if (this.projects.Project is not { } project)
        {
            return;
        }

        List<TunableBin> found = new();
        foreach ((string folder, string label) in new[]
                 {
                     (project.EditsFolder, "edits"),
                     (project.ReadsFolder, "reads"),
                     (project.ProjectFolder, "project"),
                 })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (string file in Directory.GetFiles(folder, "*.bin"))
            {
                found.Add(new TunableBin(file, label));
            }
        }

        foreach (TunableBin bin in found.OrderByDescending(f => File.GetLastWriteTime(f.Path)))
        {
            this.TunableBins.Add(bin);
        }

        foreach (string folder in new[] { project.ProjectFolder, ProjectInfo.XdfLibraryFolder })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (string file in Directory.GetFiles(folder, "*.xdf").OrderBy(f => System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            {
                TunableXdf xdf = new TunableXdf(file);
                if (!this.TunableXdfs.Contains(xdf))
                {
                    this.TunableXdfs.Add(xdf);
                }
            }
        }
    }

    /// <summary>Use this BIN for tuning: it opens (with its XDF found by itself) and the Tune page shows it.</summary>
    [RelayCommand]
    private async Task UseBinAsync(string? path)
    {
        if (this.Busy || path == null)
        {
            return;
        }

        if (this.OpenBinRequested == null)
        {
            this.Status = "There is nowhere to open the BIN yet.";
            return;
        }

        await this.OpenBinRequested(path);
    }

    /// <summary>Use this XDF instead of the auto-detected one.</summary>
    [RelayCommand]
    private async Task UseXdfAsync()
    {
        if (this.SelectedTunableXdf == null)
        {
            this.Status = "Pick an XDF from the list first (the project folder and the shared library).";
            return;
        }

        if (this.OpenXdfRequested == null)
        {
            this.Status = "There is nowhere to open the XDF yet.";
            return;
        }

        await this.OpenXdfRequested(this.SelectedTunableXdf.Path);
    }

    /// <summary>MainWindow calls this after the Tune page's engine opened (or re-opened) a BIN, so the section says
    /// what is actually loaded - including the XDF that was found for it.</summary>
    public void NoteTuneState(string binName, string xdfName)
    {
        this.TuneStateText = "Tuning: " + binName + "  ·  " + xdfName;
    }

    [ObservableProperty]
    public partial string CurrentProjectTitle { get; set; } = "none";

    [ObservableProperty]
    public partial string CurrentProjectSummary { get; set; } = "Open or make a project; its reads, tunes and recordings are kept in it.";

    [ObservableProperty]
    public partial string ProjectsFolderText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewProjectName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewProjectYear { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewProjectMake { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewProjectModel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewProjectEngine { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewProjectVin { get; set; } = string.Empty;

    /// <summary>A picker for the app's own interface, pre-filled with the saved choice.</summary>
    public DevicePickerViewModel CreatePickerViewModel() =>
        new DevicePickerViewModel(this.log, DeviceFactory.SelectionFromSettings(), this.connection.Enable4x);

    // ── Commands ──────────────────────────────────────────────────

    /// <summary>Connect to the remembered interface, or ask which one to use when none is remembered.</summary>
    [RelayCommand]
    private Task ConnectAsync() => this.ConnectFromAsync(preferSaved: true);

    /// <summary>Choose an interface with the picker and connect to it, even when one is remembered.</summary>
    [RelayCommand]
    private Task ChooseInterfaceAsync() => this.ConnectFromAsync(preferSaved: false);

    private async Task ConnectFromAsync(bool preferSaved)
    {
        if (this.Busy || this.connection.IsConnected)
        {
            return;
        }

        this.Busy = true;
        try
        {
            DeviceSelection saved = DeviceFactory.SelectionFromSettings();
            DeviceSelection selection = saved;
            if (!preferSaved || !saved.IsUsable)
            {
                if (this.PickDevice == null)
                {
                    this.Status = "No interface is remembered and there is no picker to ask.";
                    return;
                }

                (DeviceSelection Selection, bool Enable4x)? picked = await this.PickDevice();
                if (picked == null)
                {
                    this.Status = "No interface chosen.";
                    return;
                }

                selection = picked.Value.Selection;
                this.connection.Enable4x = picked.Value.Enable4x;
            }

            // Connecting resets the interface, which would collide with a running logging stream; take the lease the
            // same way a read does, and read the vehicle's details while it is held, so the page shows the PCM in one go.
            using (IDisposable lease = await this.busLease.AcquireAsync("connect", mayChangePcm: false))
            {
                if (!await this.connection.ConnectAsync(selection))
                {
                    this.Status = "The interface did not open. Choose another (Choose interface) and check it is plugged in.";
                    return;
                }

                await this.ReadIdentityAsync();
            }

            this.SaveChoice();    // the next start offers the same interface
            this.VehicleDetailsExpanded = true;    // the details were just read: show them
            this.Status = "Connected to " + this.connection.Description + ".";
        }
        finally
        {
            this.Busy = false;
        }
    }

    [RelayCommand]
    private async Task DisconnectAsync()
    {
        if (this.Busy || !this.connection.IsConnected)
        {
            return;
        }

        // The interface is not this page's to close while a read, write or verify is using it: disposing it mid-write can
        // leave the PCM unusable. (Busy is only this page's own flag; the lease is the app-wide one.)
        if (this.busLease.IsHeld)
        {
            this.Status = "A read, write or verify is using the interface. Wait for it to finish, or cancel it on the Read and write page, before disconnecting.";
            return;
        }

        this.Busy = true;
        try
        {
            // Logging stops cleanly first (its recording closes), and a resume still running from an earlier read or verify
            // must not restart logging on a closing interface.
            await this.busLease.StopLoggingAsync();
            this.connection.Disconnect();
            this.ClearIdentity();
            this.VehicleDetailsExpanded = false;    // what it said is gone; the section keeps out of the way
            this.Status = "Disconnected.";
        }
        finally
        {
            this.Busy = false;
        }
    }

    [RelayCommand]
    private async Task ReinitializeAsync()
    {
        if (this.Busy || !this.connection.IsConnected)
        {
            return;
        }

        this.Busy = true;
        try
        {
            // Re-initializing resets the interface out from under a running logging stream, so it takes the lease like
            // any other whole-bus operation. It cannot change the operating system, so logging may resume afterwards.
            using (IDisposable lease = await this.busLease.AcquireAsync("re-initialize", mayChangePcm: false))
            {
                bool ok = await this.connection.ReinitializeAsync();
                this.Status = ok ? "Interface re-initialized." : "Re-initialize failed. Disconnect and connect again.";
            }
        }
        finally
        {
            this.Busy = false;
        }
    }

    [RelayCommand]
    private async Task ReadVehicleDetailsAsync()
    {
        if (this.Busy || !this.connection.IsConnected)
        {
            return;
        }

        this.Busy = true;
        try
        {
            using (IDisposable lease = await this.busLease.AcquireAsync("vehicle details read", mayChangePcm: false))
            {
                await this.ReadIdentityAsync();
            }

            this.Status = "Vehicle details read from the PCM.";
        }
        finally
        {
            this.Busy = false;
        }
    }

    /// <summary>
    /// Ask the PCM what it is, exactly the set PCM Hammer reads: VIN, operating system (which names the type), calibration
    /// and hardware IDs, serial number, broadcast code, manufacturer enable counter and voltage. Some PCMs answer some
    /// queries with nothing; those lines say so rather than keeping an old answer.
    /// </summary>
    /// <remarks>Caller holds a bus lease.</remarks>
    private async Task ReadIdentityAsync()
    {
        // Spelled out because this namespace ends in ".Vehicle", which would otherwise be the name in scope.
        PcmHacking.Vehicle? vehicle = this.connection.Vehicle;
        if (vehicle == null)
        {
            return;
        }

        Response<string> vin = await vehicle.QueryVin();
        this.Vin = vin.Status == ResponseStatus.Success ? vin.Value : NotReported;

        uint osid = 0;
        Response<uint> os = await vehicle.QueryOperatingSystemId(CancellationToken.None);
        if (os.Status == ResponseStatus.Success)
        {
            osid = os.Value;
            this.Osid = osid.ToString();
            this.connection.NoteOperatingSystemId(osid);    // the whole app now knows what is connected
        }
        else
        {
            this.Osid = NotReported;
        }

        // Which queries a PCM answers varies by family; the same rules PCM Hammer applies, on the type just read. An
        // operating system PCM Hammer does not know comes back as Undefined, which is treated as a full-featured one.
        OSIDInfo pcm = new OSIDInfo(osid);
        PcmHacking.PcmType hardware = pcm.HardwareType;
        this.PcmType = os.Status == ResponseStatus.Success
            ? (pcm.Description.Length > 0 ? pcm.Description : "not known to PCM Hammer")
            : NotReported;

        Response<uint> calibration = await vehicle.QueryCalibrationId();
        this.CalibrationId = hardware != PcmHacking.PcmType.BlackBox && calibration.Status == ResponseStatus.Success
            ? calibration.Value.ToString()
            : NotReported;

        bool hardwareHasNoId = hardware == PcmHacking.PcmType.P05 || hardware == PcmHacking.PcmType.P05b ||
                               hardware == PcmHacking.PcmType.P10 || hardware == PcmHacking.PcmType.P12 ||
                               hardware == PcmHacking.PcmType.E54;
        Response<uint> hardwareId = await vehicle.QueryHardwareId();
        this.HardwareId = !hardwareHasNoId && hardwareId.Status == ResponseStatus.Success
            ? hardwareId.Value.ToString()
            : NotReported;

        Response<string> serial = await vehicle.QuerySerial();
        this.Serial = hardware != PcmHacking.PcmType.BlackBox && serial.Status == ResponseStatus.Success
            ? Reported(serial.Value)
            : NotReported;

        bool hardwareHasNoBcc = hardware == PcmHacking.PcmType.P04 || hardware == PcmHacking.PcmType.P04_Early ||
                                hardware == PcmHacking.PcmType.P08;
        Response<string> bcc = await vehicle.QueryBCC();
        this.Bcc = !hardwareHasNoBcc && bcc.Status == ResponseStatus.Success ? Reported(bcc.Value) : NotReported;

        Response<string> mec = await vehicle.QueryMEC();
        this.Mec = mec.Status == ResponseStatus.Success ? Reported(mec.Value) : NotReported;

        Response<string> voltage = await vehicle.QueryVoltage();
        this.Voltage = voltage.Status == ResponseStatus.Success ? Reported(voltage.Value) + " V" : NotReported;

        // The header carries the type, so the section can stay closed and still say what is connected.
        this.VehicleDetailsHeaderText = "This vehicle's PCM — " + (os.Status == ResponseStatus.Success ? this.PcmType : "not read");
    }

    /// <summary>An answer of success with nothing in it is still shown, not silently blank.</summary>
    internal static string Reported(string value) => string.IsNullOrWhiteSpace(value) ? NotReported : value;

    private void ClearIdentity()
    {
        this.PcmType = "(not read yet)";
        this.Osid = "(not read yet)";
        this.Vin = "(not read yet)";
        this.CalibrationId = "(not read yet)";
        this.HardwareId = "(not read yet)";
        this.Serial = "(not read yet)";
        this.Bcc = "(not read yet)";
        this.Mec = "(not read yet)";
        this.Voltage = "(not read yet)";
        this.VehicleDetailsHeaderText = "This vehicle's PCM — not read yet";
    }

    // ── Project commands ──────────────────────────────────────────

    [RelayCommand]
    private void OpenProject(ProjectInfo? project)
    {
        if (this.Busy || project == null)
        {
            return;
        }

        this.projects.Open(project);
        this.Status = "Project '" + project.DisplayName + "' is open. Its reads, tunes and recordings are in " + project.ProjectFolder + ".";
    }

    [RelayCommand]
    private void CloseProject()
    {
        if (this.Busy || this.projects.Project == null)
        {
            return;
        }

        string name = this.projects.Project.DisplayName;
        this.projects.Close();
        this.Status = "Project '" + name + "' closed.";
    }

    [RelayCommand]
    private void CreateProject()
    {
        if (this.Busy)
        {
            return;
        }

        string name = this.NewProjectName.Trim();
        if (name.Length == 0)
        {
            this.NewProjectExpanded = true;    // show the person where the name goes
            this.Status = "Give the new project a name first.";
            return;
        }

        ProjectInfo draft = new ProjectInfo
        {
            Name = name,
            Year = this.NewProjectYear.Trim(),
            Make = this.NewProjectMake.Trim(),
            Model = this.NewProjectModel.Trim(),
            Engine = this.NewProjectEngine.Trim(),
            Vin = this.NewProjectVin.Trim(),
        };

        ProjectInfo created = this.projects.Create(draft);
        this.projects.Open(created);
        this.Status = "Project '" + created.DisplayName + "' created in " + created.ProjectFolder + ".";
        this.NewProjectExpanded = false;    // done with the form until the next vehicle

        this.NewProjectName = string.Empty;
        this.NewProjectYear = string.Empty;
        this.NewProjectMake = string.Empty;
        this.NewProjectModel = string.Empty;
        this.NewProjectEngine = string.Empty;
        this.NewProjectVin = string.Empty;
    }

    [RelayCommand]
    private async Task ChooseProjectsFolderAsync()
    {
        if (this.Busy)
        {
            return;
        }

        if (this.PickFolder == null)
        {
            this.Status = "There is no folder chooser in this view.";
            return;
        }

        string? folder = await this.PickFolder();
        if (folder == null)
        {
            return;
        }

        this.projects.ChooseProjectsFolder(folder);
        this.Status = "Projects are now kept in " + this.projects.ProjectsFolder + ".";
    }

    // ── Following the services ────────────────────────────────────

    private void OnConnectionChanged()
    {
        this.IsConnected = this.connection.IsConnected;
        this.ConnectionText = this.connection.Description;
    }

    private void OnProjectsChanged() => this.RefreshProjects();

    private void RefreshProjects()
    {
        this.Projects.Clear();
        foreach (ProjectInfo project in this.projects.ListProjects())
        {
            this.Projects.Add(project);
        }

        ProjectInfo? open = this.projects.Project;
        this.CurrentProjectTitle = open?.DisplayName ?? "none";
        this.ProjectHeaderText = "Project — " + (open?.DisplayName ?? "none");
        this.HasOpenProject = open != null;
        if (open != null && this.EditDetailsExpanded)
        {
            this.LoadEditFields();    // the open project changed under an open form: show the new one
        }

        this.CurrentProjectSummary = open == null
            ? "Open or make a project; its reads, tunes and recordings are kept in it."
            : open.Summary + ". Reads, tunes and recordings are in " + open.ProjectFolder + ".";
        this.ProjectsFolderText = this.projects.ProjectsFolder;
        if (open == null)
        {
            this.TuneStateText = "No BIN is open for tuning yet.";    // the project (and its BIN) is gone
        }

        this.RefreshTunableFiles();    // a different project's BINs and XDFs
    }
}
