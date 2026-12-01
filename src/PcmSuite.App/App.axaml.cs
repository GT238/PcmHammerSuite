using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PcmSuite.App.Services;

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

            desktop.MainWindow = new MainWindow(log, connection, busLease, projects);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
