using Avalonia;

namespace PcmSuite.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        PcmSuite.Tuning.Core.Models.CrashLog.Install("PcmSuiteApp");
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
