using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PcmSuite.Tuner.UI.Services;
using PcmSuite.Tuner.UI.ViewModels;
using PcmSuite.Tuner.UI.Views;

namespace GmPcmTuner.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Keep this app's own data where it has always been.
        TunerPaths.DataFolderOverride = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GmPcmTuner");
        TunerPaths.LiveLogsFolderOverride = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GmPcmTuner", "Live logs");
        ThemeSettings.Apply(ThemeSettings.Load());
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel();
            var window = new MainWindow { DataContext = vm };
            desktop.MainWindow = window;
            // A BIN given on the command line (or by double-clicking it) opens once the window is up.
            string? file = desktop.Args?.FirstOrDefault(a => !a.StartsWith('-'));
            if (file is not null)
            {
                window.Opened += async (_, _) => await vm.OpenFromHostAsync(file);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
