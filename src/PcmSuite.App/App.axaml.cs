using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PcmSuite.App.Services;

// The tests reach the services' internal seams (the hand-built-device path, the save-choice hook).
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("PcmSuite.App.Tests")]

namespace PcmSuite.App;

public partial class App : global::Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The app's shared services, one instance each (section 4 of the plan): the log everything reports into, the
            // one interface connection, the rule that keeps one talker on it, and the open project. The window hands them
            // to the pages as they are built.
            AppLog log = new AppLog();
            ConnectionService connection = new ConnectionService(log);
            BusLease busLease = new BusLease(log);
            ProjectService projects = new ProjectService();

            // The interface picker offers what this app does: reading, writing and logging both need the full serial
            // catalog, and J2534 is a Windows facility, which this is.
            PcmHacking.DeviceCatalog.Use = PcmHacking.DeviceUse.Any;
            PcmHacking.DeviceCatalog.J2534Available = true;

            desktop.MainWindow = new MainWindow(log, connection, busLease, projects);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
