using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite;

/// <summary>
/// The suite's Setup page: what every tab shares. The interface connection (connect, disconnect, re-initialize: the shell does them,
/// because they involve handing the connection between tabs), the projects folder and the open project (the Tuner's own projects
/// page, shown here instead of in the Tuner's menu), the Logger's settings (instead of its Configuration tab), and PCM Hammer's
/// settings window.
/// </summary>
public partial class SetupView : UserControl
{
    private readonly SuiteConnection? connection;
    private readonly ProjectsView? projects;

    public SetupView()
    {
        // Only for the XAML designer.
        this.InitializeComponent();
    }

    public SetupView(
        SuiteConnection connection,
        TuneViewModel tune,
        PCMLoggerAvalonia.ViewModels.MainWindowViewModel logger,
        Func<Task> connect,
        Func<Task> disconnect,
        Func<Task> reinitialize,
        Func<Task> flashSettings)
    {
        this.connection = connection;
        this.InitializeComponent();
        this.Connect = connect;
        this.Disconnect = disconnect;
        this.Reinitialize = reinitialize;
        this.FlashSettings = flashSettings;

        this.LoggerSection.DataContext = logger;

        this.projects = new ProjectsView(tune) { IsEmbedded = true, Host = this.ShowOverlayAsync, Confirm = this.ConfirmAsync };
        this.projects.CloseRequested += (_, _) => this.projects.Refresh();    // after opening or making a project
        this.ProjectsHost.Content = this.projects;
        tune.ProjectChanged += _ => Avalonia.Threading.Dispatcher.UIThread.Post(() => this.projects.Refresh());

        connection.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(this.ShowConnection);
        this.ShowConnection();
        this.ShowFolder();
    }

    private Func<Task> Connect { get; } = () => Task.CompletedTask;

    private Func<Task> Disconnect { get; } = () => Task.CompletedTask;

    private Func<Task> Reinitialize { get; } = () => Task.CompletedTask;

    private Func<Task> FlashSettings { get; } = () => Task.CompletedTask;

    private void ShowConnection()
    {
        bool connected = this.connection?.Device != null;
        this.InterfaceText.Text = this.connection?.Description ?? "Not connected";
        this.ConnectButton.IsVisible = !connected;
        this.DisconnectButton.IsVisible = connected;
        this.ReinitializeButton.IsVisible = connected;
    }

    private void ShowFolder()
    {
        this.FolderText.Text = ProjectInfo.DefaultProjectsRoot;
        this.StandardFolderButton.IsVisible = ProjectsLocation.Chosen != null;
    }

    private async void OnConnect(object? sender, RoutedEventArgs e) => await this.Connect();

    private async void OnDisconnect(object? sender, RoutedEventArgs e) => await this.Disconnect();

    private async void OnReinitialize(object? sender, RoutedEventArgs e) => await this.Reinitialize();

    private async void OnFlashSettings(object? sender, RoutedEventArgs e) => await this.FlashSettings();

    private async void OnChangeFolder(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        IStorageFolder? start = await top.StorageProvider.TryGetFolderFromPathAsync(ProjectInfo.DefaultProjectsRoot);
        IReadOnlyList<IStorageFolder> picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the folder for your projects",
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });

        string? folder = picked.Count == 1 ? picked[0].TryGetLocalPath() : null;
        if (folder != null)
        {
            this.UseFolder(folder);
        }
    }

    private void OnStandardFolder(object? sender, RoutedEventArgs e) => this.UseFolder(null);

    private void UseFolder(string? folder)
    {
        string before = ProjectInfo.DefaultProjectsRoot;
        try
        {
            ProjectsLocation.Choose(folder);
        }
        catch (Exception ex)
        {
            this.FolderMessage.Text = "Could not use that folder: " + ex.Message;
            this.FolderMessage.IsVisible = true;
            return;
        }

        this.ShowFolder();
        this.projects?.Refresh();
        bool changed = !string.Equals(before, ProjectInfo.DefaultProjectsRoot, StringComparison.OrdinalIgnoreCase);
        this.FolderMessage.Text = changed
            ? $"Projects, the XDF library and the Reference BINs now go in {ProjectInfo.DefaultProjectsRoot}. Nothing was moved: projects in {before} " +
              "stay there (open one with \"Open a project folder...\", or move the folders across yourself)."
            : string.Empty;
        this.FolderMessage.IsVisible = changed;
    }

    /// <summary>Show a page (new project, a question) over the Setup page until it asks to close.</summary>
    private Task ShowOverlayAsync(OverlayPage page)
    {
        page.Confirm ??= this.ConfirmAsync;

        TaskCompletionSource done = new();
        Border card = new()
        {
            Background = this.TryFindResource("SolidBackgroundFillColorBaseBrush", this.ActualThemeVariant, out object? bg) && bg is IBrush background
                ? background
                : Brushes.Black,
            BorderBrush = this.TryFindResource("ControlElevationBorderBrush", this.ActualThemeVariant, out object? b) && b is IBrush brush
                ? brush
                : Brushes.Gray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Margin = new Thickness(12),
            MaxWidth = 820,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = page.StretchHeight ? VerticalAlignment.Stretch : VerticalAlignment.Center,
            Child = page,
        };

        // The dimmed backdrop also stops clicks reaching the page underneath.
        Grid backdrop = new() { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Children = { card } };
        this.OverlayLayer.Children.Add(backdrop);
        this.OverlayLayer.IsVisible = true;

        page.CloseRequested += (_, _) =>
        {
            this.OverlayLayer.Children.Remove(backdrop);
            this.OverlayLayer.IsVisible = this.OverlayLayer.Children.Count > 0;
            done.TrySetResult();
        };

        return done.Task;
    }

    private async Task<bool> ConfirmAsync(string title, string text, string yesLabel)
    {
        ConfirmPage page = new(title, text, yesLabel, "Cancel");
        await this.ShowOverlayAsync(page);
        return page.Answer;
    }
}
