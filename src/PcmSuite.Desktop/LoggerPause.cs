using LoggerViewModel = PCMLoggerAvalonia.ViewModels.MainWindowViewModel;

namespace PcmSuite;

/// <summary>
/// Lets the Logger keep the shared interface until Flash actually needs it. Before a Flash operation that talks to the PCM,
/// <see cref="PauseAsync"/> disconnects the Logger (closing any recording) and remembers what it was doing: which parameters were
/// ticked, their units and zoom flags, and whether it was logging. After the operation, <see cref="ResumeAsync"/> reconnects it in
/// the background and puts all that back. Reconnecting asks the PCM for its operating system again, because a write can change it,
/// and keeps trying for a while, because a read or write ends by restarting the PCM.
/// </summary>
public sealed class LoggerPause
{
    private readonly LoggerViewModel logger;
    private readonly Action<string> report;

    // What the Logger was doing when Flash took the interface; null when nothing is paused.
    private Snapshot? paused;
    private CancellationTokenSource? resuming;

    public LoggerPause(LoggerViewModel logger, Action<string> report)
    {
        this.logger = logger;
        this.report = report;
    }

    /// <summary>How long to keep trying to reconnect, and how long to wait between tries.</summary>
    public int Attempts { get; init; } = 7;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The reconnect running in the background after a Flash operation (completed when there is none).</summary>
    public Task Resuming { get; private set; } = Task.CompletedTask;

    /// <summary>True while the Logger is paused for Flash or being reconnected afterwards.</summary>
    public bool IsPaused => this.paused != null;

    /// <summary>For Flash's BeforeBusUse: stop any reconnect still running, then disconnect the Logger, remembering its state.</summary>
    public async Task<bool> PauseAsync()
    {
        await this.CancelResumeAsync();

        if (this.logger.IsConnected)
        {
            this.paused = Snapshot.Of(this.logger);
            await this.logger.ToggleConnectionCommand.ExecuteAsync(null);    // stops logging and recording, lets go of the interface
            this.report(this.paused.WasLogging
                ? "Logging paused while Flash uses the interface; it resumes when Flash is done."
                : "Logger disconnected while Flash uses the interface; it reconnects when Flash is done.");
        }

        return true;
    }

    /// <summary>For Flash's AfterBusUse: reconnect the Logger in the background (returns at once) if it was paused.</summary>
    public Task ResumeAsync()
    {
        if (this.paused is not { } snapshot)
        {
            return Task.CompletedTask;
        }

        CancellationTokenSource cts = new();
        this.resuming = cts;
        this.Resuming = this.ReconnectAsync(snapshot, cts.Token);
        return Task.CompletedTask;
    }

    /// <summary>Stop a reconnect in progress and forget what was paused (the interface is being closed).</summary>
    public async Task ForgetAsync()
    {
        await this.CancelResumeAsync();
        this.paused = null;
    }

    private async Task CancelResumeAsync()
    {
        this.resuming?.Cancel();
        try
        {
            await this.Resuming;
        }
        catch
        {
            // Cancelled or failed: either way it is over.
        }

        this.resuming = null;
    }

    private async Task ReconnectAsync(Snapshot snapshot, CancellationToken token)
    {
        try
        {
            for (int attempt = 0; attempt < this.Attempts; attempt++)
            {
                if (attempt > 0)
                {
                    this.report("Waiting for the PCM to answer after the Flash operation, then the Logger reconnects...");
                    await Task.Delay(this.RetryDelay, token);
                }

                token.ThrowIfCancellationRequested();
                await this.logger.ConnectCommand.ExecuteAsync(null);
                if (this.logger.IsConnected)
                {
                    snapshot.Restore(this.logger);
                    this.paused = null;
                    if (snapshot.WasLogging)
                    {
                        this.logger.StartCommand.Execute(null);
                    }

                    this.report(snapshot.WasLogging ? "Logging resumed." : "Logger reconnected.");
                    return;
                }
            }

            this.paused = null;
            this.report("The Logger could not reconnect after the Flash operation (" + this.logger.StatusText + "). Open the Logger tab to try again.");
        }
        catch (OperationCanceledException)
        {
            // Another Flash operation took the interface, or it is being closed: what was paused is still remembered.
        }
    }

    /// <summary>The Logger's parameter choices and whether it was logging.</summary>
    private sealed record Snapshot(
        bool WasLogging,
        string ProfileName,
        HashSet<string> Enabled,
        HashSet<string> Zoomed,
        Dictionary<string, string> Units)
    {
        public static Snapshot Of(LoggerViewModel logger) => new(
            logger.IsLogging,
            logger.ProfileName,
            logger.ParameterRows.Where(r => r.Enabled).Select(r => r.Id).ToHashSet(),
            logger.ParameterRows.Where(r => r.Zoom).Select(r => r.Id).ToHashSet(),
            logger.ParameterRows.Where(r => !string.IsNullOrEmpty(r.SelectedUnit)).ToDictionary(r => r.Id, r => r.SelectedUnit));

        /// <summary>Tick the same parameters again (the reconnect loaded the default profile instead), with the same units.</summary>
        public void Restore(LoggerViewModel logger)
        {
            foreach (PCMLoggerAvalonia.ViewModels.ParameterRow row in logger.ParameterRows)
            {
                row.Enabled = this.Enabled.Contains(row.Id);
                row.Zoom = this.Zoomed.Contains(row.Id);
                if (this.Units.TryGetValue(row.Id, out string? unit) && row.UnitOptions.Contains(unit))
                {
                    row.SelectedUnit = unit;
                }
            }

            logger.ProfileName = this.ProfileName;
        }
    }
}
