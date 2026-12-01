using Avalonia.Controls;
using Avalonia.Layout;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App;

/// <summary>
/// The new interface's shell: navigation on the left, the page on the right, the interface and project at the bottom. The pages are
/// placeholders for now; each says what it will hold. They are built one at a time on the engines (PCM Hammer's PcmLibrary and the
/// Tuner's engine), while the current suite (src/PcmSuite.Desktop) carries on beside it.
/// </summary>
public partial class MainWindow : Window
{
    private static readonly Dictionary<string, (string Title, string Plan)> Pages = new()
    {
        ["vehicle"] = ("Vehicle",
            "The vehicle you are working on: connect the interface once, see the PCM it finds (type, operating system, VIN), and " +
            "pick or make its project. Everything else in the app works on this vehicle and its project."),
        ["readwrite"] = ("Read and write",
            "Read the PCM into the project, write a tune from the project back to it, and verify. Built on PCM Hammer's read and " +
            "write managers and its kernels. Logging pauses on its own while these run."),
        ["log"] = ("Log",
            "Choose parameters, watch them live, record a drive into the project. Built on PCM Hammer's logging engine."),
        ["tune"] = ("Tune",
            "Open a BIN from the project with its XDF, edit tables, compare, and save with the checksums corrected and the GM check " +
            "shown. Built on the Tuner's engine. Live values from the Log page show on the tables."),
        ["settings"] = ("Settings",
            "The projects folder, the interface's defaults, the look of the app."),
    };

    public MainWindow()
    {
        this.InitializeComponent();
        this.BuildText.Text = $"Version {BuildInfo.Version} · PCM Hammer {BuildInfo.HammerCommit} · Tuner {BuildInfo.TunerCommit} · " +
                              $"engines: {EngineName(typeof(PcmHacking.Vehicle))}, {EngineName(typeof(ProjectInfo))}";
        this.Navigation.SelectedIndex = 0;
    }

    /// <summary>The engine assembly a type comes from, to show the app is built on it.</summary>
    private static string EngineName(Type type) => type.Assembly.GetName().Name ?? "?";

    private void OnNavigate(object? sender, SelectionChangedEventArgs e)
    {
        if (this.Navigation.SelectedItem is not ListBoxItem { Tag: string key } || !Pages.TryGetValue(key, out var page))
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
