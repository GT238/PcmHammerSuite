using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PcmSuite.Tuner.UI.Services;
using PcmSuite.Tuner.UI.ViewModels;
using PcmSuite.Tuner.UI.Views;

namespace PcmSuite;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        PcmSuite.Base.UI.Services.AppIdentity.Name = "PcmSuite";
        // Data folders are PcmSuite's own; the first run copies over what the earlier GmPcmTuner build kept.
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        TunerPaths.DataFolderOverride = Path.Combine(appData, "PcmSuite");
        TunerPaths.LiveLogsFolderOverride = Path.Combine(docs, "PcmSuite", "Live logs");
        CopyEarlierData(Path.Combine(appData, "GmPcmTuner"), TunerPaths.DataFolderOverride);
        CopyEarlierData(Path.Combine(docs, "GmPcmTuner", "Live logs"), TunerPaths.LiveLogsFolderOverride);
        PcmSuite.Base.UI.Services.ThemeSettings.Apply(PcmSuite.Base.UI.Services.ThemeSettings.Load());
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The flasher joins the Tuner and the Logger: its menu goes in the menu bar and its page shows in the work area. It and the Logger take the adapter in turns.
            var flasher = new PcmSuite.Hammer.UI.Services.HammerHost(() => desktop.MainWindow);
            PcmSuite.Base.UI.Services.ModulePages.Add(flasher);
            var vm = new MainWindowViewModel();
            var window = new MainWindow { DataContext = vm };
            desktop.MainWindow = window;
            window.Closed += (_, _) => _ = flasher.ShutdownAsync();   // save the flasher's logs if asked, and let go of the adapter
            // A BIN given on the command line (or by double-clicking it) opens once the window is up.
            string? file = desktop.Args?.FirstOrDefault(a => !a.StartsWith('-'));
            if (file is not null)
            {
                window.Opened += async (_, _) => await vm.OpenFromHostAsync(file);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Copies (never moves) an earlier build's files into the new folder, once: only when the new folder does not exist yet.</summary>
    private static void CopyEarlierData(string from, string to)
    {
        try
        {
            if (!Directory.Exists(from) || Directory.Exists(to)) return;
            foreach (string dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
        }
        catch (Exception)
        {
            // Starting fresh is fine; the earlier files are untouched.
        }
    }
}
