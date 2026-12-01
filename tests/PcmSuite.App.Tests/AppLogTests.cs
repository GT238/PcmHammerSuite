using PcmHacking;
using PcmSuite.App.Services;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The app log is the ILogger every engine reports into. What matters: both user and debug messages are kept (the current
/// suite drops the debug half when its screens share a connection), the newest are kept when the log fills, and the
/// progress reports land somewhere a page can bind to later.
/// </summary>
public class AppLogTests
{
    [Fact]
    public void UserAndDebugMessagesAreKept_InOrder_WithTheirKind()
    {
        AppLog log = new AppLog();
        log.AddUserMessage("first");
        log.AddDebugMessage("second");
        log.AddUserMessage("third");

        Assert.Equal(3, log.Entries.Count);
        Assert.False(log.Entries[0].IsDebug);
        Assert.Equal("first", log.Entries[0].Message);
        Assert.True(log.Entries[1].IsDebug);
        Assert.Equal("second", log.Entries[1].Message);
        Assert.False(log.Entries[2].IsDebug);
    }

    [Fact]
    public void EntryLogged_RaisesForEachEntry_OnTheLoggingThread()
    {
        AppLog log = new AppLog();
        List<AppLog.Entry> seen = new List<AppLog.Entry>();
        log.EntryLogged += seen.Add;

        log.AddUserMessage("one");
        log.AddDebugMessage("two");

        Assert.Equal(new[] { "one", "two" }, seen.Select(e => e.Message));
    }

    [Fact]
    public void WhenTheLogFills_TheNewestEntriesAreKept()
    {
        AppLog log = new AppLog();
        for (int n = 0; n < AppLog.MaxEntries + 10; n++)
        {
            log.AddDebugMessage(n.ToString());
        }

        Assert.Equal(AppLog.MaxEntries, log.Entries.Count);
        Assert.Equal("10", log.Entries[0].Message);                 // the first ten were dropped
        Assert.Equal((AppLog.MaxEntries + 9).ToString(), log.Entries[^1].Message);
    }

    [Fact]
    public void ProgressReports_AreKept_ForPagesToBindTo_AndResetClearsThem()
    {
        AppLog log = new AppLog();
        int changes = 0;
        log.StatusChanged += () => changes++;

        log.StatusUpdateActivity("Reading PCM Contents...");
        log.StatusUpdatePercentDone("42.5%");
        log.StatusUpdateProgressBar(0.425, visible: true);
        Assert.Equal("Reading PCM Contents...", log.Activity);
        Assert.Equal("42.5%", log.PercentDone);
        Assert.Equal(42.5, log.ProgressPercent);
        Assert.True(log.ProgressVisible);

        log.StatusUpdateReset();
        Assert.Equal(string.Empty, log.Activity);
        Assert.Equal(string.Empty, log.PercentDone);
        Assert.Equal(0, log.ProgressPercent);
        Assert.False(log.ProgressVisible);
        Assert.Equal(4, changes);
    }

    [Fact]
    public void BuildDetails_SaysWhatTheBuildIs()
    {
        AppLog log = new AppLog();

        Assert.Contains("PcmSuite", log.BuildDetails);
        Assert.Contains("PcmTuner commit:", log.BuildDetails);
        Assert.Contains("PCM Hammer commit:", log.BuildDetails);
    }
}
