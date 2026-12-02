using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using PcmSuite.App.Pages.Help;
using PcmSuite.App.Pages.Log;
using PcmSuite.App.Pages.Logs;
using PcmSuite.App.Pages.ReadWrite;
using PcmSuite.App.Pages.Settings;
using PcmSuite.App.Pages.TroubleCodes;
using PcmSuite.App.Pages.Tune;
using PcmSuite.App.Pages.Vehicle;
using PcmSuite.App.Services;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App;

/// <summary>
/// The new interface's shell: navigation on the left, the page on the right, the interface and project at the bottom. The
/// pages are placeholders for now; each says what it will hold. They are built one at a time on the engines (PCM Hammer's
/// PcmLibrary and the Tuner's engine), while the current suite (src/PcmSuite.Desktop) carries on beside it. The status line
/// comes from the shared services (ConnectionService and ProjectService), so it is right whichever page is showing.
/// </summary>
public partial class MainWindow : Window
{
    private static readonly Dictionary<string, (string Title, string Plan)> Pages = new();

    private readonly AppLog log;
    private readonly ConnectionService connection;
    private readonly BusLease busLease;
    private readonly ProjectService projects;
    private readonly VehicleViewModel vehicle;
    private readonly ReadWriteViewModel readWrite;
    private readonly LogViewModel logPage;
    private readonly TroubleCodesViewModel troubleCodes;
    private readonly TuneViewModel tune;
    private readonly SettingsViewModel settings;
    private readonly HelpViewModel help;
    private readonly LogsViewModel logs;

    // The XAML runtime loader and the designer construct with no arguments; the app itself passes the real services (see
    // App.OnFrameworkInitializationCompleted). Nothing built here is ever shown.
    public MainWindow() : this(new AppLog(), new ConnectionService(new AppLog()), new BusLease(new AppLog()), new ProjectService())
    {
    }

    public MainWindow(AppLog log, ConnectionService connection, BusLease busLease, ProjectService projects)
    {
        this.log = log;
        this.connection = connection;
        this.busLease = busLease;
        this.projects = projects;
        this.vehicle = new VehicleViewModel(log, connection, busLease, projects);
        this.readWrite = new ReadWriteViewModel(log, connection, busLease, projects);
        this.logPage = new LogViewModel(log, connection, busLease, projects);
        this.troubleCodes = new TroubleCodesViewModel(log, connection, () => this.logPage.RunningController);
        this.settings = new SettingsViewModel(connection, projects);
        this.help = new HelpViewModel(log);
        this.logs = new LogsViewModel(log);
        this.tune = new TuneViewModel
        {
            // Projects live on the Vehicle page and profiles on the Log page; the Tune page only needs their outputs.
            ShowProjectControls = false,
            LogFolderProvider = () => this.projects.Project?.LogsFolder,
            ProfilesFolderProvider = () => LogProfileCatalog.SharedFolder,
            LiveSource = new LogLiveSource(this.logPage),    // the Log page's readings, drawn on the tables
        };

        // The Tune page's "Send to Read and write": the saved BIN passed the checksum check, so select it for writing.
        this.tune.SendToFlashRequested += path =>
        {
            this.readWrite.HandOffBin(path);
            this.Navigation.SelectedItem = this.Navigation.Items
                .OfType<ListBoxItem>()
                .First(item => item.Tag as string == "readwrite");
        };

        // The Vehicle page owns the project and the BIN, and drives the Tune page's engine from there: the Tune page
        // itself never opens a file. Afterwards the Vehicle page's section says what is actually loaded. The gate keeps
        // the engine's one job at a time: opening a project and picking a BIN would otherwise run into each other.
        this.vehicle.OpenBinRequested = async path =>
        {
            await this.UseTuneEngineAsync(() => this.tune.OpenBinAsync(path));
            this.vehicle.NoteTuneState(this.tune.BinName, this.tune.XdfName);
        };
        this.vehicle.OpenXdfRequested = async path =>
        {
            await this.UseTuneEngineAsync(() => this.tune.OpenXdfAsync(path));
            this.vehicle.NoteTuneState(this.tune.BinName, this.tune.XdfName);
        };

        this.InitializeComponent();
        this.BuildText.Text = $"Version {BuildInfo.Version} · PCM Hammer {BuildInfo.HammerCommit} · Tuner {BuildInfo.TunerCommit} · " +
                              $"engines: {EngineName(typeof(PcmHacking.Vehicle))}, {EngineName(typeof(ProjectInfo))}";
        this.Navigation.SelectedIndex = 0;

        this.connection.Changed += this.OnServicesChanged;
        this.projects.Changed += this.OnServicesChanged;
        this.projects.Changed += this.OnProjectChangedForTune;
        this.Closing += this.OnWindowClosing;
        this.Closed += (_, _) =>
        {
            this.connection.Changed -= this.OnServicesChanged;
            this.projects.Changed -= this.OnServicesChanged;
            this.projects.Changed -= this.OnProjectChangedForTune;
            this.Closing -= this.OnWindowClosing;
        };
        this.UpdateStatusLine();
    }

    /// <summary>The close handler has finished its work (asked, stopped logging, closed the interface); the flag stops it running again.</summary>
    private bool closeConfirmed;

    // Closing while the handler is still working (a second click on the close button) is ignored, not run twice.
    private bool closing;

    /// <summary>
    /// Closing the window. Never while a read, write or verify is using the interface: ending the program in the middle of a
    /// flash can leave the PCM unusable, so the window stays open and says why. Otherwise: ask about unsaved tuning edits,
    /// then stop logging (its recording closes) and close the interface, and only then close.
    /// </summary>
    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (this.closeConfirmed)
        {
            return;
        }

        e.Cancel = true;
        if (this.closing)
        {
            return;
        }

        this.closing = true;
        try
        {
            if (this.busLease.IsHeld)
            {
                await new QuestionWindow(
                    "An operation is running",
                    "A read, write or verify is using the interface. Closing now can leave the PCM unusable. Wait for it to finish, " +
                    "or cancel it on the Read and write page, then close.",
                    informationOnly: true).ShowDialog<bool>(this);
                return;
            }

            if (this.tune.IsDirty &&
                !await new QuestionWindow(
                    "Unsaved tuning edits",
                    this.tune.BinName + " has edits that are not saved. Close anyway and lose them?").ShowDialog<bool>(this))
            {
                return;
            }

            // The dialogs above give an operation time to start: check again before touching the interface.
            if (this.busLease.IsHeld)
            {
                return;
            }

            await this.ShutDownInterfaceAsync();
            this.closeConfirmed = true;

            // Asked for once this handler has returned: closing a window from inside its own Closing event is not reliable
            // when the handler had nothing to wait for and so finished at once.
            Dispatcher.UIThread.Post(this.Close);
        }
        finally
        {
            this.closing = false;
        }
    }

    /// <summary>Stop logging (the recording closes with it) and close the interface, so nothing is left open when the program ends.</summary>
    internal async Task ShutDownInterfaceAsync()
    {
        await this.busLease.StopLoggingAsync();
        this.connection.Disconnect();
    }

    /// <summary>The engine assembly a type comes from, to show the app is built on it.</summary>
    private static string EngineName(Type type) => type.Assembly.GetName().Name ?? "?";

    // For the tests (InternalsVisibleTo): the shared view models and services the wiring runs through.
    internal VehicleViewModel Vehicle => this.vehicle;
    internal TuneViewModel Tune => this.tune;
    internal ProjectService Projects => this.projects;

    /// <summary>One Tune-engine job at a time (opening a project, a BIN or an XDF all rebuild the same state).</summary>
    private readonly SemaphoreSlim tuneGate = new SemaphoreSlim(1, 1);

    private async Task UseTuneEngineAsync(Func<Task> job)
    {
        await this.tuneGate.WaitAsync();
        try
        {
            await job();
        }
        finally
        {
            this.tuneGate.Release();
        }
    }

    /// <summary>The Vehicle page, the first one built (section 5.1 of the plan).</summary>
    private VehiclePage MakeVehiclePage() => new VehiclePage { DataContext = this.vehicle };

    /// <summary>The Read and write page (section 5.2 of the plan).</summary>
    private ReadWritePage MakeReadWritePage() => new ReadWritePage { DataContext = this.readWrite };

    /// <summary>The Log page (section 5.3 of the plan).</summary>
    private LogPage MakeLogPage() => new LogPage { DataContext = this.logPage };

    /// <summary>The Trouble codes page: read and clear codes without stopping a running log.</summary>
    private TroubleCodesPage MakeTroubleCodesPage() => new TroubleCodesPage { DataContext = this.troubleCodes };

    /// <summary>The Tune page (section 5.4 A): the Tuner's engine with the app's own views around it.</summary>
    private TunePage MakeTunePage()
    {
        if (this.projects.Project is { } project && this.tune.CurrentProject?.ProjectFolder != project.ProjectFolder)
        {
            _ = this.OpenProjectInTuneAsync(project);   // also opens the project's last BIN with its XDF, in the background
        }

        return new TunePage { DataContext = this.tune };
    }

    /// <summary>The Settings page: projects folder, the remembered interface, the look.</summary>
    private SettingsPage MakeSettingsPage() => new SettingsPage { DataContext = this.settings };

    /// <summary>The Help page: how the app works, searchable; About and credits live here too.</summary>
    private HelpPage MakeHelpPage() => new HelpPage { DataContext = this.help };

    /// <summary>The Logs page: everything the engines reported.</summary>
    private LogsPage MakeLogsPage() => new LogsPage { DataContext = this.logs };

    /// <summary>Open a project in the Tune page's engine (its best BIN and XDF with it) and tell the Vehicle page, so
    /// its section says what is loaded. Safe to call from any thread; the engine runs on the UI thread, where the app
    /// changes the project.</summary>
    private async Task OpenProjectInTuneAsync(ProjectInfo project)
    {
        try
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                await this.UseTuneEngineAsync(() => this.tune.OpenProjectAsync(project));
            }
            else
            {
                await Dispatcher.UIThread.InvokeAsync(() => this.UseTuneEngineAsync(() => this.tune.OpenProjectAsync(project)));
            }

            this.vehicle.NoteTuneState(this.tune.BinName, this.tune.XdfName);
        }
        catch (Exception exception)
        {
            this.log.AddUserMessage("Opening the project for tuning failed: " + exception.Message);
        }
    }

    /// <summary>A project opened or closed (on the Vehicle page): the Tune page's engine follows it, so its BIN is
    /// already loaded by the time the Tune page is visited.</summary>
    private void OnProjectChangedForTune()
    {
        if (this.projects.Project is { } project)
        {
            _ = this.OpenProjectInTuneAsync(project);
        }
        else
        {
            this.tune.CloseProject();
        }
    }

    /// <summary>The status line follows the services wherever the change came from (engines can be off the UI thread).</summary>
    private void OnServicesChanged() => Dispatcher.UIThread.Post(this.UpdateStatusLine);

    private void UpdateStatusLine()
    {
        string project = this.projects.Project is { } open ? open.DisplayName : "none";
        this.StatusText.Text = $"Interface: {this.connection.Description}  ·  Project: {project}";
    }

    private void OnNavigate(object? sender, SelectionChangedEventArgs e)
    {
        if (this.Navigation.SelectedItem is not ListBoxItem { Tag: string key })
        {
            return;
        }

        // The Vehicle page is real (section 5.1); the rest are placeholders described in the dictionary. Checked before
        // the dictionary, because "vehicle" is not in it.
        if (key == "vehicle")
        {
            this.Page.Content = this.MakeVehiclePage();
            return;
        }

        if (key == "readwrite")
        {
            this.Page.Content = this.MakeReadWritePage();
            return;
        }

        if (key == "log")
        {
            this.Page.Content = this.MakeLogPage();
            return;
        }

        if (key == "codes")
        {
            this.Page.Content = this.MakeTroubleCodesPage();
            return;
        }

        if (key == "tune")
        {
            this.Page.Content = this.MakeTunePage();
            return;
        }

        if (key == "help")
        {
            this.Page.Content = this.MakeHelpPage();
            return;
        }

        if (key == "logs")
        {
            this.Page.Content = this.MakeLogsPage();
            return;
        }

        if (key == "settings")
        {
            this.Page.Content = this.MakeSettingsPage();
            return;
        }

        if (!Pages.TryGetValue(key, out var page))
        {
            return;
        }

        this.Page.Content = new StackPanel
        {
            Spacing = 12,
            MaxWidth = 760,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children =
            {
                new TextBlock { Text = page.Title, FontSize = 26, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new TextBlock { Text = page.Plan, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.8 },
                new TextBlock { Text = "Not built yet.", Opacity = 0.5, FontStyle = Avalonia.Media.FontStyle.Italic },
            },
        };
    }
}
