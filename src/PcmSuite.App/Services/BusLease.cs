using PcmHacking;

namespace PcmSuite.App.Services;

/// <summary>
/// The "one talker" rule: only one thing speaks to the PCM at a time. A page that reads, writes or verifies takes a lease
/// with <see cref="AcquireAsync"/>; while it is held, logging is paused (its recording closes with the session - the PCM's
/// answers would otherwise arrive mixed with log rows), and when the lease is handed back logging resumes in the background,
/// retrying while the PCM restarts after a kernel operation. This is the current suite's LoggerPause behaviour
/// (src/PcmSuite.Desktop/LoggerPause.cs), moved onto PCM Hammer's <see cref="LoggingController"/> directly so it needs no
/// screen. Short exchanges that must not disturb a running session (reading or clearing trouble codes) do not take a lease:
/// they use the controller's BorrowBusAsync, which suspends the stream for a moment without stopping it.
///
/// An operation that may change the PCM (a write) is different: the operating system may be a different one afterwards, so
/// the old controller and columns must not be restarted. The caller passes mayChangePcm and, when the lease is handed back,
/// <see cref="PcmMayHaveChanged"/> tells the Log page to rebuild (query the operating system again, rebuild the parameters
/// and a new controller) and whether logging should start again once it has.
/// </summary>
public sealed class BusLease
{
    private readonly AppLog log;

    // One lease at a time. Pages disable their own buttons while an operation runs; this keeps the rule true even if a
    // future caller forgets to.
    private readonly SemaphoreSlim oneAtATime = new SemaphoreSlim(1, 1);

    // The Log page's logging loop and the columns it is logging: what a pause remembers and a resume starts again.
    private LoggingController? logging;
    private IReadOnlyList<LogColumn>? columns;

    // True from a pause until the resume succeeds, gives up, or is forgotten. What was logging stays in logging/columns.
    private bool paused;
    private CancellationTokenSource? resuming;

    public BusLease(AppLog log)
    {
        this.log = log;
    }

    /// <summary>How many times a resume tries to start logging, and how long it waits between tries (a kernel operation
    /// restarts the PCM, which takes about ten seconds).</summary>
    public int Attempts { get; init; } = 7;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long one attempt to start logging may take before it counts as failed.</summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>The resume running in the background after a lease is handed back (completed when there is none).</summary>
    public Task Resuming { get; private set; } = Task.CompletedTask;

    /// <summary>True while logging is paused for a lease, or being started again afterwards.</summary>
    public bool IsPaused => this.paused;

    /// <summary>
    /// True while a lease is held: a read, write, verify, identify or re-initialize is using the interface right now.
    /// Nothing may close or dispose the interface then - pulling it from under a write can leave the PCM unusable - so
    /// Disconnect and closing the window refuse while this is true.
    /// </summary>
    public bool IsHeld => this.oneAtATime.CurrentCount == 0;

    /// <summary>Whether the Log page currently has a logging loop registered for pausing. For the tests.</summary>
    internal bool HasRegisteredLogging => this.logging != null;

    /// <summary>
    /// Raised when a lease that may have changed the PCM (a write) is handed back, instead of a resume. The flag is
    /// whether logging was running when the lease was taken: the Log page rebuilds - query the operating system again,
    /// rebuild the parameters and a new controller - and starts logging again if the flag is set. Raised on the thread
    /// that handed the lease back.
    /// </summary>
    public event Action<bool>? PcmMayHaveChanged;

    /// <summary>
    /// Tell the lease what the Log page is logging, so a pause can remember it and a resume can start the same thing again.
    /// Called whenever the pair changes: when the controller is created for a connection, and when the logged columns
    /// change (including a live Reconfigure). Null when there is nothing to pause.
    /// </summary>
    public void SetLogging(LoggingController? controller, IReadOnlyList<LogColumn>? columns)
    {
        this.logging = controller;
        this.columns = controller == null ? null : columns;
    }

    /// <summary>
    /// Take the interface for a whole-bus operation. Pauses logging if it is running - the purpose names the operation in
    /// the log - and the returned lease hands the interface back on Dispose. A read or verify passes mayChangePcm: false
    /// and logging resumes as before; a write passes true, and the Log page rebuilds instead of resuming (the operating
    /// system may have changed). A second caller waits here until the first lease is disposed.
    /// </summary>
    public async Task<IDisposable> AcquireAsync(string purpose, bool mayChangePcm)
    {
        await this.oneAtATime.WaitAsync();
        try
        {
            // Stop a resume still running from the previous lease, so it cannot start logging under the new one.
            await this.CancelResumeAsync();

            if (this.logging is { } logging && logging.IsRunning && this.columns is { } columns)
            {
                this.paused = true;
                await logging.StopAsync();    // waits for the loop to release the bus; the recording closes with the session
                this.log.AddUserMessage(
                    "Logging paused while the " + purpose + " uses the interface. It resumes when the " + purpose + " is done.");
            }

            return new Lease(this, mayChangePcm);
        }
        catch
        {
            this.oneAtATime.Release();
            throw;
        }
    }

    /// <summary>
    /// Stop a resume in progress and forget what was paused: the interface is going away (disconnect), so there is nothing
    /// left to resume. The Log page starts again on its own when the interface comes back.
    /// </summary>
    public async Task ForgetAsync()
    {
        await this.CancelResumeAsync();
        this.paused = false;
    }

    /// <summary>
    /// Stop logging for good before the interface goes away (Disconnect, closing the window): cancel a resume in progress,
    /// stop the running loop - which closes any recording - and forget what was paused. The Log page hears about it through
    /// the controller's own Stopped event. Do not call this while a lease is held (see <see cref="IsHeld"/>).
    /// </summary>
    public async Task StopLoggingAsync()
    {
        await this.CancelResumeAsync();
        this.paused = false;
        if (this.logging is { IsRunning: true } running)
        {
            await running.StopAsync();
        }
    }

    /// <summary>Start the resume in the background (the lease is being disposed): return at once, retrying as it goes.</summary>
    private void ResumeAfterLease()
    {
        if (!this.paused)
        {
            return;
        }

        if (this.logging is not { } logging || this.columns is not { } columns)
        {
            return;
        }

        CancellationTokenSource cts = new CancellationTokenSource();
        this.resuming = cts;
        this.Resuming = this.ResumeAsync(logging, columns, cts.Token);
    }

    /// <summary>
    /// A lease that may have changed the PCM (a write) is done: the old controller and columns must not be restarted,
    /// because the operating system may be a different one now. Forget the pause and leave the rest to the Log page, which
    /// is told whether it was logging (and so whether to start again once it has rebuilt).
    /// </summary>
    private void InvalidateAfterWrite()
    {
        bool wasLogging = this.paused;
        this.paused = false;
        this.PcmMayHaveChanged?.Invoke(wasLogging);
    }

    private async Task ResumeAsync(LoggingController logging, IReadOnlyList<LogColumn> columns, CancellationToken token)
    {
        try
        {
            for (int attempt = 0; attempt < this.Attempts; attempt++)
            {
                if (attempt > 0)
                {
                    this.log.AddUserMessage("Waiting for the PCM to answer after the operation, then logging resumes...");
                    await Task.Delay(this.RetryDelay, token);
                }

                token.ThrowIfCancellationRequested();
                if (await this.TryStartAsync(logging, columns, token))
                {
                    this.paused = false;
                    this.log.AddUserMessage("Logging resumed.");
                    return;
                }
            }

            this.paused = false;
            this.log.AddUserMessage("Logging could not resume after the operation. Start it again on the Log page.");
        }
        catch (OperationCanceledException)
        {
            // Another lease took the interface, or it is being closed: what was logging is still remembered.
        }
    }

    /// <summary>
    /// Start the logging loop and wait to see whether its session opened. Start returns at once; the loop reports its own
    /// outcome through Started (the PCM answered, the session is polling) or Failed (it did not). True when logging is
    /// running again.
    /// </summary>
    private async Task<bool> TryStartAsync(LoggingController logging, IReadOnlyList<LogColumn> columns, CancellationToken token)
    {
        TaskCompletionSource<bool> settled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnStarted() => settled.TrySetResult(true);
        void OnFailed(Exception _) => settled.TrySetResult(false);

        logging.Started += OnStarted;
        logging.Failed += OnFailed;
        try
        {
            logging.Start(columns);
            while (true)
            {
                Task finished = await Task.WhenAny(settled.Task, Task.Delay(this.StartTimeout, token));
                if (finished == settled.Task)
                {
                    return settled.Task.Result;
                }

                // Nothing was decided within the timeout. A session that opens after all would then run on unwatched, so
                // stop the controller and let the next attempt begin clean.
                await logging.StopAsync();
                return false;
            }
        }
        finally
        {
            logging.Started -= OnStarted;
            logging.Failed -= OnFailed;
        }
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

        this.resuming?.Dispose();
        this.resuming = null;
    }

    /// <summary>A held lease: the interface belongs to whoever has it, and disposing it resumes logging or, after an
    /// operation that may have changed the PCM, tells the Log page to rebuild instead.</summary>
    private sealed class Lease : IDisposable
    {
        private readonly BusLease owner;
        private readonly bool mayChangePcm;
        private bool disposed;

        public Lease(BusLease owner, bool mayChangePcm)
        {
            this.owner = owner;
            this.mayChangePcm = mayChangePcm;
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            try
            {
                if (this.mayChangePcm)
                {
                    this.owner.InvalidateAfterWrite();
                }
                else
                {
                    this.owner.ResumeAfterLease();
                }
            }
            finally
            {
                this.owner.oneAtATime.Release();
            }
        }
    }
}
