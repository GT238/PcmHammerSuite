using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PcmSuite;

/// <summary>
/// The suite's shell. Every tab shares two things, shown in the bar at the top:
/// <list type="bullet">
/// <item>One interface connection (<see cref="SuiteConnection"/>), opened once and handed to PCM Hammer's Flash and Logger screens
/// through their HostDevice hooks. One screen talks through it at a time: arriving at Flash releases the Logger, arriving at the
/// Logger releases Flash, and nothing changes hands during a read, write or verify. The Logger stays connected while the Tuner
/// shows, for the live trace.</item>
/// <item>One project (the Tuner's): Flash reads are saved in its reads folder and Flash's file picker starts in it, the Logger
/// records into its logs folder, and the Tuner opens its BINs.</item>
/// </list>
/// </summary>
public partial class MainWindow : Window
{
    private const int SetupTab = 0;
    private const int FlashTab = 1;
    private const int LoggerTab = 2;
    private const int TuneTab = 3;
    private const int HelpTab = 5;

    private readonly PCMHammerAvalonia.ViewModels.MainWindowViewModel flash = new();

    // The Logger's connection and settings are managed here (Setup), so its Connect button and Configuration tab are hidden.
    private readonly PCMLoggerAvalonia.ViewModels.MainWindowViewModel logger = new() { IsHostManaged = true };
    private readonly SuiteConnection connection;

    private int currentTab = SetupTab;
    private bool switching;

    // A BIN or XDF given on the command line (for example "Open with" from Explorer), opened in the Tuner at start.
    private readonly string? startupFile;

    public MainWindow() : this(null)
    {
    }

    public MainWindow(string? startupFile)
    {
        this.startupFile = startupFile is { Length: > 0 } && File.Exists(startupFile) ? Path.GetFullPath(startupFile) : null;
        InitializeComponent();

        // Starts at 1920 x 1080; on a smaller screen, shrink to fit instead of opening off the edge.
        this.Opened += async (_, _) =>
        {
            // Fit the screen first, before anything slow happens, so the status bar is never under the taskbar.
            if (this.Screens.ScreenFromWindow(this) is { } screen)
            {
                double maxWidth = screen.WorkingArea.Width / screen.Scaling;
                double maxHeight = screen.WorkingArea.Height / screen.Scaling;
                if (this.Width > maxWidth || this.Height > maxHeight)
                {
                    this.Width = Math.Min(this.Width, maxWidth);
                    this.Height = Math.Min(this.Height, maxHeight);
                    this.Position = screen.WorkingArea.Position;
                }
            }

            // Reopen the project that was open last time, with its BIN (unless a file was given to open instead).
            try
            {
                await this.tune.RestoreLastProjectAsync(this.startupFile == null);
                if (this.startupFile != null)
                {
                    this.Tabs.SelectedIndex = TuneTab;
                    if (Path.GetExtension(this.startupFile).Equals(".xdf", StringComparison.OrdinalIgnoreCase))
                    {
                        await this.tune.OpenXdfAsync(this.startupFile);
                    }
                    else
                    {
                        await this.tune.ImportBinAsync(this.startupFile, copyIntoProject: false);
                    }
                }
            }
            catch (Exception ex)
            {
                this.ShellStatus.Text = "Could not reopen the last project: " + ex.Message;
            }
        };

        // The one interface connection, which the Flash and Logger screens take from the suite instead of opening their own.
        this.connection = new SuiteConnection(this, message => this.ShellStatus.Text = message);
        this.flash.HostDevice = this.connection.ProvideAsync;
        this.logger.HostDevice = this.connection.ProvideAsync;
        this.connection.Changed += this.ShowConnection;

        // PCM Hammer's desktop layouts: the flasher's menu / side panel / status bar, and the logger's full desktop view
        // (not the phone-style views, which are what PcmSuite showed at first).
        this.FlashHost.Content = new FlashDesktopView { DataContext = this.flash };
        this.LoggerHost.Content = new PCMLoggerAvalonia.Views.MainView { DataContext = this.logger };
        this.tune = new Tune.TuneViewModel
        {
            LogFolderProvider = () => this.logger.LogFolder,
            LiveSource = new LoggerLiveSource(this.logger),
            ProfilesFolderProvider = () => Tune.LogProfileCatalog.SharedFolder,

            // Projects are chosen on Setup, so the Tuner's menu leaves out its Project section.
            ShowProjectControls = false,
        };

        // One profile folder for the Logger and the Tune tab: put the tuning profiles that ship with PcmSuite into
        // it (never overwriting a file the user has edited).
        Tune.LogProfileCatalog.Seed(Path.Combine(AppContext.BaseDirectory, "Profiles"), Tune.LogProfileCatalog.SharedFolder);

        // The one project: the Logger records into its logs folder, Flash saves reads in its reads folder and opens BINs from its
        // folder. Closing the project puts both back where they were.
        string defaultLogFolder = this.logger.LogFolder;
        this.tune.ProjectChanged += project =>
        {
            this.logger.LogFolder = project != null ? project.LogsFolder : defaultLogFolder;
            this.flash.HostReadsFolder = project?.ReadsFolder;
            this.flash.HostBinFolder = project?.ProjectFolder;

            // The project can change off the UI thread (it is restored while the window opens): update the bar on the UI thread.
            string name = project?.DisplayName ?? "None";
            Avalonia.Threading.Dispatcher.UIThread.Post(() => this.ProjectText.Text = name);
        };

        this.tuneView = new Tune.TuneView { DataContext = this.tune };
        this.TuneHost.Content = this.tuneView;
        this.SetupHost.Content = new SetupView(
            this.connection,
            this.tune,
            this.logger,
            this.ConnectFromSetupAsync,
            this.DisconnectFromSetupAsync,
            this.ReinitializeFromSetupAsync,
            () => this.flash.SettingsCommand.ExecuteAsync(null));
        this.helpView = new HelpView(SuiteHelp.Topics(), SuiteHelp.Tasks());
        this.HelpHost.Content = this.helpView;
        this.LogsHost.Content = new LogsView("PcmSuite");
        this.AboutHost.Content = new AboutView("PcmSuite");
        this.CreditsHost.Content = new CreditsView("PcmSuite-credits.html", "PcmTuner-credits.html", "PcmHammer-credits.html");

        // "?" in the Tuner: open the Help tab at the right topic and section.
        this.tune.HelpRequested += topic =>
        {
            string[] parts = topic.Split('#', 2);
            this.helpView.Show(parts[0], parts.Length > 1 ? parts[1] : null);
            this.Tabs.SelectedIndex = HelpTab;
        };

        // The flasher loads its PCM kernels from files beside the exe (or a Kernels folder there), else from the copies a local
        // build embeds in PcmSuite.dll (build/PcmHammerKernels.targets). Shared builds leave them out, because PCM Hammer only
        // permits redistributing them inside its official releases: tell the user instead of failing later.
        if (!HasKernels())
        {
            this.ShellStatus.Text = "Kernel files not found, so this build cannot read or write a PCM. Build PcmSuite yourself on Windows " +
                                    "with the m68k-elf toolchain installed (it then builds them in), or copy the Kernel-*.bin files from an " +
                                    "official PCM Hammer release into this folder (" + AppContext.BaseDirectory + ").";
        }

        // "Send to Flash": the Flash screen takes the saved file for its next Write (or Verify), instead of its file picker.
        this.tune.SendToFlashRequested += path =>
        {
            this.flash.PreselectedBinPath = path;
            this.flashFileHint = path;
            this.Tabs.SelectedIndex = FlashTab;
        };

        // A new project that starts with a read from the PCM: Flash's Read saves in the project's reads folder.
        this.tune.FlashReadRequested += project => this.Tabs.SelectedIndex = FlashTab;

        // Logging profiles: the Logger opens a profile through its own file picker and cannot be handed a path,
        // so the shell switches tabs and puts the profile's path on the clipboard for it.
        this.tune.UseProfileRequested += async path =>
        {
            this.loggerProfileHint = path;
            if (this.Clipboard != null)
            {
                await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(this.Clipboard, path);
            }

            this.Tabs.SelectedIndex = LoggerTab;
        };

        // Closing the window must not lose unsaved tuning edits, must not kill a flash operation half-way through,
        // and must stop logging (which closes the log file) and close the interface before the app exits.
        this.Closing += async (_, e) =>
        {
            if (this.closeConfirmed)
            {
                return;
            }

            if (this.flash.IsOperationRunning)
            {
                e.Cancel = true;
                this.ShellStatus.Text = "A flash operation is running. Wait for it to finish, or Cancel it, before closing PcmSuite.";
                return;
            }

            if (!this.tune.IsDirty && this.connection.Device == null && !this.logger.IsConnected)
            {
                return;
            }

            e.Cancel = true;

            if (this.tune.IsDirty)
            {
                // The question is shown over the Tune screen, so bring that screen up first.
                this.Tabs.SelectedIndex = TuneTab;
                if (!await this.tuneView.ConfirmDiscardAsync())
                {
                    return;
                }
            }

            await this.DisconnectAllAsync();
            this.closeConfirmed = true;
            this.Close();
        };
    }

    private readonly HelpView helpView;
    private readonly Tune.TuneViewModel tune;
    private readonly Tune.TuneView tuneView;
    private bool closeConfirmed;

    // True while the Logger is still connected although another tab is showing (for the Tuner's live trace).
    private bool loggerInBackground;

    private string? flashFileHint;
    private string? loggerProfileHint;

    private async void OnTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Controls inside the tabs (their own tab strips, combo boxes) raise this event too.
        if (!ReferenceEquals(e.Source, this.Tabs) || this.switching)
        {
            return;
        }

        int next = this.Tabs.SelectedIndex;
        int previous = this.currentTab;
        if (next == previous || next < 0)
        {
            return;
        }

        this.switching = true;
        try
        {
            // Never take the interface away in the middle of a read, write or verify.
            if (previous == FlashTab && this.flash.IsOperationRunning)
            {
                this.Tabs.SelectedIndex = previous;
                this.ShellStatus.Text = "A flash operation is running. Wait for it to finish, or Cancel it, before switching tabs.";
                return;
            }

            string message = string.Empty;
            if (previous == FlashTab)
            {
                // Flash lets go of the interface (it stays open, for the next tab).
                this.flash.ReleaseDevice();
            }

            if (next == FlashTab && this.logger.IsConnected)
            {
                // Flash talks to the PCM on its own: the Logger stops logging and lets go first.
                this.loggerInBackground = false;
                await this.logger.ToggleConnectionCommand.ExecuteAsync(null);
                message = "Logger stopped so Flash can use the interface. ";
            }
            else if (previous == LoggerTab && next != LoggerTab && this.logger.IsConnected)
            {
                // Logger -> Tuner (or Help): the Logger keeps logging so the Tuner can follow the engine live.
                this.loggerInBackground = true;
                message = next == TuneTab ? "Logger stays connected for the live trace (switch Live on in a table). " : string.Empty;
            }

            if (next == LoggerTab)
            {
                this.loggerInBackground = false;
            }

            this.currentTab = next;
            if (next == HelpTab)
            {
                this.helpView.Refresh();
            }

            message += await this.HandOverAsync(next);
            this.ShellStatus.Text = message + this.ArrivalHint(next);
        }
        finally
        {
            this.switching = false;
        }
    }

    /// <summary>Give the open interface to the Flash or Logger screen arriving on screen (nothing when none is open).</summary>
    private async Task<string> HandOverAsync(int tab)
    {
        if (this.connection.Device == null)
        {
            return string.Empty;
        }

        if (tab == FlashTab && this.flash.SelectedDevice == null)
        {
            await this.flash.SelectDeviceCommand.ExecuteAsync(null);
        }
        else if (tab == LoggerTab && !this.logger.IsConnected)
        {
            await this.logger.ConnectCommand.ExecuteAsync(null);
            return this.logger.IsConnected ? string.Empty : this.logger.StatusText + " ";
        }

        return string.Empty;
    }

    private async Task ConnectFromSetupAsync()
    {
        if (await this.connection.ConnectAsync())
        {
            this.ShellStatus.Text = $"Connected: {this.connection.Description}. The Flash and Logger tabs use this connection.";
        }
    }

    private async Task DisconnectFromSetupAsync()
    {
        if (this.flash.IsOperationRunning)
        {
            this.ShellStatus.Text = "A flash operation is running. Wait for it to finish, or Cancel it, before disconnecting.";
            return;
        }

        await this.DisconnectAllAsync();
        this.ShellStatus.Text = "Interface disconnected.";
    }

    /// <summary>Take the interface back from the screens, start it again, and leave it for the next tab to pick up.</summary>
    private async Task ReinitializeFromSetupAsync()
    {
        if (this.flash.IsOperationRunning)
        {
            this.ShellStatus.Text = "A flash operation is running. Wait for it to finish, or Cancel it, first.";
            return;
        }

        if (this.logger.IsConnected)
        {
            await this.logger.ToggleConnectionCommand.ExecuteAsync(null);
        }

        this.loggerInBackground = false;
        this.flash.ReleaseDevice();
        this.ShellStatus.Text = await this.connection.ReinitializeAsync()
            ? $"{this.connection.Description} re-initialized."
            : $"{this.connection.Description} did not answer. Check the cable and power, or Disconnect and Connect again.";
    }

    /// <summary>Stop the Logger, let Flash go, then close the interface.</summary>
    private async Task DisconnectAllAsync()
    {
        if (this.logger.IsConnected)
        {
            // Stops logging and recording; the interface is the suite's, so the Logger only lets go of it.
            await this.logger.ToggleConnectionCommand.ExecuteAsync(null);
        }

        this.loggerInBackground = false;
        this.flash.ReleaseDevice();
        this.connection.Disconnect();
    }

    private void ShowConnection() => this.ConnectionText.Text = this.connection.Description;

    private void OnSetup(object? sender, RoutedEventArgs e) => this.Tabs.SelectedIndex = SetupTab;

    /// <summary>
    /// Can the flasher find any kernel: a Kernel-*.bin beside the exe or in its Kernels folder (where PCM Hammer's loader looks
    /// first), or one embedded in PcmSuite.dll by a local build?
    /// </summary>
    private static bool HasKernels()
    {
        string kernels = Path.Combine(AppContext.BaseDirectory, "Kernels");
        return Directory.GetFiles(AppContext.BaseDirectory, "Kernel-*.bin").Length > 0
               || (Directory.Exists(kernels) && Directory.GetFiles(kernels, "Kernel-*.bin").Length > 0)
               || typeof(MainWindow).Assembly.GetManifestResourceNames().Any(n => n.StartsWith("Kernel-", StringComparison.OrdinalIgnoreCase));
    }

    private string ArrivalHint(int tab)
    {
        if (tab == LoggerTab && this.loggerProfileHint != null)
        {
            string hint = $"Profile '{Path.GetFileNameWithoutExtension(this.loggerProfileHint)}' is ready: its path is on the clipboard. " +
                          "Use Params → Open Profile and paste the path into the file name box.";
            this.loggerProfileHint = null;
            return hint;
        }

        if (tab == FlashTab && this.flashFileHint != null)
        {
            string hint = $"Ready to flash {Path.GetFileName(this.flashFileHint)}: Write PCM uses it (no file picker)." +
                          (this.connection.Device == null ? " Connect the interface on Setup first." : string.Empty);
            this.flashFileHint = null;
            return hint;
        }

        if (this.connection.Device == null && tab is FlashTab or LoggerTab)
        {
            return "Connect the interface on Setup to use it here.";
        }

        return tab switch
        {
            FlashTab when this.tune.CurrentProject is { } p => $"Read PCM saves in the project's reads folder ({p.ReadsFolder}).",
            LoggerTab when this.tune.CurrentProject is { } p => $"Recordings go to {p.LogsFolder}.",
            _ => string.Empty,
        };
    }
}
