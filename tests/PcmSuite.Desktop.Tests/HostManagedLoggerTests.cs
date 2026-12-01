using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Xunit;
using LoggerView = PCMLoggerAvalonia.Views.MainView;
using LoggerViewModel = PCMLoggerAvalonia.ViewModels.MainWindowViewModel;

namespace PcmSuite.Desktop.Tests;

/// <summary>
/// PcmSuite manages the Logger's connection and settings on its Setup page, so it switches the Logger to IsHostManaged: its
/// Connect button and Configuration tab are hidden, and it opens on Parameters. The Logger on its own keeps them. These run
/// PCM Hammer's real Logger view in Avalonia's headless mode (no window on screen).
/// </summary>
public class HostManagedLoggerTests
{
    // PCM Hammer's view models post to Avalonia's UI thread: make sure the headless session owns it first.
    public HostManagedLoggerTests() => _ = HeadlessUi.Session;

    private static HeadlessUnitTestSession Session => HeadlessUi.Session;

    /// <summary>The Logger view, shown in a headless window, and what the tests look at.</summary>
    private static (bool ConnectVisible, bool ConfigurationVisible, string SelectedTab) Show(Func<LoggerViewModel> create)
    {
        return Session.Dispatch(
            () =>
            {
                // Made on Avalonia's UI thread, as in the app: the view model posts to it.
                LoggerViewModel model = create();
                LoggerView view = new() { DataContext = model };
                Window window = new() { Content = view, Width = 1200, Height = 800 };
                window.Show();

                Button connect = view.GetLogicalDescendants().OfType<Button>()
                    .Single(b => ReferenceEquals(b.Command, model.ToggleConnectionCommand));
                TabControl tabs = view.FindControl<TabControl>("ViewTabs")!;
                TabItem configuration = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, "Configuration"));
                string selected = (tabs.SelectedItem as TabItem)?.Header?.ToString() ?? "(none)";

                var result = (connect.IsVisible, configuration.IsVisible, selected);
                window.Close();
                return result;
            },
            CancellationToken.None).GetAwaiter().GetResult();
    }

    [Fact]
    public void HostManaged_HidesConnectAndConfiguration_AndOpensOnParameters()
    {
        var shown = Show(() => new LoggerViewModel { IsHostManaged = true });

        Assert.False(shown.ConnectVisible);
        Assert.False(shown.ConfigurationVisible);
        Assert.Equal("Parameters", shown.SelectedTab);
    }

    [Fact]
    public void OnItsOwn_TheLoggerKeepsConnectAndConfiguration()
    {
        var shown = Show(() => new LoggerViewModel());

        Assert.True(shown.ConnectVisible);
        Assert.True(shown.ConfigurationVisible);
        Assert.Equal("Configuration", shown.SelectedTab);
    }
}

/// <summary>
/// One headless Avalonia session for the whole test run. Avalonia has one UI thread per process, and PCM Hammer's view models post
/// to it, so the session's thread must own it before any test makes a view model. Every test class that makes one touches
/// <see cref="Session"/> in its constructor: the first starts the session and waits until its thread owns the dispatcher; the others
/// wait for that.
/// </summary>
internal static class HeadlessUi
{
    private static readonly Lazy<HeadlessUnitTestSession> Started = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);

    public static HeadlessUnitTestSession Session => Started.Value;

    private static HeadlessUnitTestSession Start()
    {
        HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(TestApp));
        session.Dispatch(() => Avalonia.Threading.Dispatcher.UIThread.VerifyAccess(), CancellationToken.None).GetAwaiter().GetResult();
        return session;
    }

    private sealed class TestApp : Application
    {
        public override void Initialize() => this.Styles.Add(new FluentTheme());
    }
}
