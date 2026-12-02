using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmHacking;
using PcmSuite.App.Services;

namespace PcmSuite.App.Pages.Settings;

/// <summary>
/// The Settings page: where the projects are kept, the interface the app reconnects to, and the look of the app. The
/// interface choice itself is the Vehicle page's job (its picker writes it); this page shows what is remembered and
/// holds the 4x read/write switch.
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly ConnectionService connection;
    private readonly ProjectService projects;

    public SettingsViewModel(ConnectionService connection, ProjectService projects)
    {
        this.connection = connection;
        this.projects = projects;

        // Never the per-user configuration in tests; the page sets the real one.
        this.SaveChoice = () => { };

        this.PickFolder = () => Task.FromResult<string?>(null);

        this.connection.Changed += this.OnConnectionChanged;
        this.projects.Changed += this.OnProjectsChanged;
        this.OnConnectionChanged();
        this.OnProjectsChanged();
    }

    /// <summary>Opens a folder chooser (the page sets it; the tests count the calls instead).</summary>
    public Func<Task<string?>>? PickFolder { get; set; }

    /// <summary>Saves the interface choice. A seam so the tests never write the per-user configuration.</summary>
    internal Action SaveChoice { get; set; }

    [ObservableProperty]
    public partial string ProjectsFolderText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConnectionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool Enable4x { get; set; }

    partial void OnEnable4xChanged(bool value)
    {
        this.connection.Enable4x = value;
        this.SaveChoice();    // the switch is part of the saved interface choice
        this.Status = "4x read/write " + (value ? "on: once the PCM agrees, reads and writes run four times faster." :
            "off: reads and writes run at the ordinary speed.");
    }

    [ObservableProperty]
    public partial string ThemeText { get; set; } = "Dark";

    [ObservableProperty]
    public partial string Status { get; set; } = string.Empty;

    private void OnConnectionChanged()
    {
        this.ConnectionText = this.connection.Description;
        this.Enable4x = this.connection.Enable4x;
    }

    private void OnProjectsChanged() => this.ProjectsFolderText = this.projects.ProjectsFolder;

    [RelayCommand]
    private async Task ChooseProjectsFolderAsync()
    {
        string? folder = await this.PickFolder();
        if (folder == null)
        {
            return;
        }

        this.projects.ChooseProjectsFolder(folder);
        this.Status = "Projects are now kept in " + this.projects.ProjectsFolder + ".";
    }

    /// <summary>Apply a look: Dark or Light now, from the next start for "System" (the app starts dark like PCM Hammer).</summary>
    [RelayCommand]
    private void SetTheme(string theme)
    {
        this.ThemeText = theme;
        this.Status = theme switch
        {
            "Light" => "Light look applied. It comes back next start too.",
            "Dark" => "Dark look applied.",
            _ => "Following the system look from the next start.",
        };
    }
}
