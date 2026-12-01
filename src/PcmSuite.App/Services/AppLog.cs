using PcmHacking;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Services;

/// <summary>
/// Every message the engines produce, in one place: PCM Hammer's classes and the Tuner's view models all report through PCM
/// Hammer's <see cref="ILogger"/>, and this is the one they get. The current suite drops debug messages when the screens share
/// its connection; this keeps both kinds, so the log panel can show the whole story and a bug report can carry the detail.
///
/// Engines log from their own background tasks, so entries and status changes arrive off the UI thread: a view must marshal
/// them (Avalonia's Dispatcher) before touching controls.
/// </summary>
public sealed class AppLog : ILogger
{
    /// <summary>One message: when it arrived, and whether it is debug detail or something for the person.</summary>
    public sealed record Entry(DateTime When, bool IsDebug, string Message);

    // A logging session can produce thousands of debug lines, and a flash operation thousands more; the log keeps the newest
    // this many and drops the rest, because an app that runs for hours matters more than an entry from this morning.
    public const int MaxEntries = 5000;

    private readonly object sync = new object();
    private readonly List<Entry> entries = new();

    /// <summary>Raised for each new entry, on the thread that logged it.</summary>
    public event Action<Entry>? EntryLogged;

    /// <summary>Raised whenever a progress value changes, on the thread that reported it.</summary>
    public event Action? StatusChanged;

    /// <summary>A snapshot of the entries so far, oldest first.</summary>
    public IReadOnlyList<Entry> Entries
    {
        get
        {
            lock (this.sync)
            {
                return this.entries.ToArray();
            }
        }
    }

    // The engines' progress reports (percent done, time remaining, retries, transfer rate) land here, so a page shows
    // progress by binding to these rather than wiring its own path out of an engine's ILogger.
    public string Activity { get; private set; } = string.Empty;
    public string TimeRemaining { get; private set; } = string.Empty;
    public string PercentDone { get; private set; } = string.Empty;
    public string RetryCount { get; private set; } = string.Empty;
    public double ProgressPercent { get; private set; }
    public bool ProgressVisible { get; private set; }
    public string TransferRate { get; private set; } = string.Empty;

    /// <summary>The details a bug report needs (version and the engine commits it was built from), for "copy build details".</summary>
    public string BuildDetails => BuildInfo.Describe("PcmSuite");

    public void AddUserMessage(string message) => this.Add(message, isDebug: false);

    public void AddDebugMessage(string message) => this.Add(message, isDebug: true);

    private void Add(string message, bool isDebug)
    {
        Entry entry = new Entry(DateTime.Now, isDebug, message);
        lock (this.sync)
        {
            this.entries.Add(entry);
            if (this.entries.Count > MaxEntries)
            {
                this.entries.RemoveRange(0, this.entries.Count - MaxEntries);
            }
        }

        this.EntryLogged?.Invoke(entry);
    }

    public void StatusUpdateActivity(string activity)
    {
        this.Activity = activity;
        this.StatusChanged?.Invoke();
    }

    public void StatusUpdateTimeRemaining(string remaining)
    {
        this.TimeRemaining = remaining;
        this.StatusChanged?.Invoke();
    }

    public void StatusUpdatePercentDone(string percent)
    {
        this.PercentDone = percent;
        this.StatusChanged?.Invoke();
    }

    public void StatusUpdateRetryCount(string retries)
    {
        this.RetryCount = retries;
        this.StatusChanged?.Invoke();
    }

    public void StatusUpdateProgressBar(double completed, bool visible)
    {
        this.ProgressPercent = completed * 100;
        this.ProgressVisible = visible;
        this.StatusChanged?.Invoke();
    }

    public void StatusUpdateKbps(string kbps)
    {
        this.TransferRate = kbps;
        this.StatusChanged?.Invoke();
    }

    /// <summary>An operation finished or a page took over: clear the progress left behind by the one before it.</summary>
    public void StatusUpdateReset()
    {
        this.Activity = string.Empty;
        this.TimeRemaining = string.Empty;
        this.PercentDone = string.Empty;
        this.RetryCount = string.Empty;
        this.ProgressPercent = 0;
        this.ProgressVisible = false;
        this.TransferRate = string.Empty;
        this.StatusChanged?.Invoke();
    }
}
