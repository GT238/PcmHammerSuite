using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;

namespace PcmSuite.App.Tests;

/// <summary>
/// One headless Avalonia session for the whole test run. Avalonia has one UI thread per process, and the view models post
/// to it, so the session's thread must own it before any test makes a view - the same arrangement the Desktop tests use.
/// Tests that make no views never touch this.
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
