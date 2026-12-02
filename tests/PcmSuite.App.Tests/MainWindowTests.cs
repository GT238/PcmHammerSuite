using Avalonia.Controls;
using Avalonia.Headless;
using PcmSuite.App;
using PcmSuite.App.Services;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The shell's own navigation: it opens on the Vehicle page, and coming back to Vehicle after another page shows the
/// Vehicle page again - not the previous page's content, which is exactly what went wrong once the placeholder
/// dictionary stopped mentioning Vehicle.
/// </summary>
[Collection("scratch folders")]
public class MainWindowTests : IDisposable
{
    private readonly string? oldData;
    private readonly string? oldDocs;

    public MainWindowTests()
    {
        // The shell builds a ProjectService even in its parameterless constructor; point it at a scratch folder.
        this.oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        this.oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        string scratch = Path.Combine(Path.GetTempPath(), "PcmSuiteAppTests", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", Path.Combine(scratch, "data"));
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", Path.Combine(scratch, "docs"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.oldDocs);
    }

    [Fact]
    public void TheShell_OpensOnTheVehiclePage_AndShowsItAgain_WhenYouComeBack()
    {
        _ = HeadlessUi.Session;

        (string? Startup, string Away, string Other, string Back) shown = HeadlessUi.Session.Dispatch(
            () =>
            {
                MainWindow window = new MainWindow();
                window.Show();
                ListBox navigation = window.Navigation;
                string startup = window.Page.Content?.GetType().Name ?? "(nothing)";

                navigation.SelectedIndex = 1;    // Read and write
                string away = window.Page.Content?.GetType().Name ?? "(nothing)";
                navigation.SelectedIndex = 2;    // Log
                string other = window.Page.Content?.GetType().Name ?? "(nothing)";
                navigation.SelectedIndex = 0;    // Vehicle again
                string back = window.Page.Content?.GetType().Name ?? "(nothing)";

                window.Close();
                return (startup, away, other, back);
            },
            CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal("VehiclePage", shown.Startup);
        Assert.Equal("ReadWritePage", shown.Away);    // the real Read and write page (section 5.2)
        Assert.Equal("LogPage", shown.Other);         // the real Log page (section 5.3)
        Assert.Equal("VehiclePage", shown.Back);
    }

    [Fact]
    public void TheTroubleCodesPage_IsItsOwnPageInTheMenu()
    {
        _ = HeadlessUi.Session;

        string shown = HeadlessUi.Session.Dispatch(
            () =>
            {
                MainWindow window = new MainWindow();
                window.Show();
                window.Navigation.SelectedIndex = 3;    // Trouble codes
                string name = window.Page.Content?.GetType().Name ?? "(nothing)";
                window.Close();
                return name;
            },
            CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal("TroubleCodesPage", shown);
    }

    [Fact]
    public void TheTunePage_IsItsOwnPageInTheMenu()
    {
        _ = HeadlessUi.Session;

        string shown = HeadlessUi.Session.Dispatch(
            () =>
            {
                MainWindow window = new MainWindow();
                window.Show();
                window.Navigation.SelectedIndex = 4;    // Tune
                string name = window.Page.Content?.GetType().Name ?? "(nothing)";
                window.Close();
                return name;
            },
            CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal("TunePage", shown);
    }
}
