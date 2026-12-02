using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmHacking;
using PcmSuite.App.Services;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.ReadWrite;

/// <summary>
/// The Read and write page: read the PCM into the open project's reads folder (dated name), verify a file against the
/// PCM, and write a file from the project back to it - through PCM Hammer's ReadManager and WriteManager with their own
/// checks, confirmations and warnings, exactly as they stand. The questions the managers ask (file paths, yes/no
/// prompts) are answered by this page's dialogs, given through the delegates below; the PCM type question is answered
/// "detect automatically", as PCM Hammer's own interface does. Every operation takes a bus lease, so logging pauses
/// around it and resumes after; a write's lease is one that may have changed the PCM, so the Log page rebuilds rather
/// than resuming.
///
/// The managers report progress through the ILogger, which lands in the AppLog; this view model follows it (marshalled
/// through UiInvoke, because engines report from their working threads) for the progress bar and time remaining.
/// </summary>
public partial class ReadWriteViewModel : ObservableObject
{
    private readonly AppLog log;
    private readonly ConnectionService connection;
    private readonly BusLease busLease;
    private readonly ProjectService projects;

    private CancellationTokenSource? cancellation;

    public ReadWriteViewModel(AppLog log, ConnectionService connection, BusLease busLease, ProjectService projects)
    {
        this.log = log;
        this.connection = connection;
        this.busLease = busLease;
        this.projects = projects;

        // The services change on the thread that changed them (always the UI thread in the app, where the page's own
        // commands do the opening); the log's progress can arrive from any engine thread, and is marshalled by UiInvoke.
        this.connection.Changed += this.OnConnectionChanged;
        this.projects.Changed += this.OnProjectsChanged;
        this.log.StatusChanged += this.OnLogStatusChanged;
        this.log.EntryLogged += this.OnLogEntry;

        // Without a dialog to ask with, the only safe answer is no - and said so, rather than a silent guess.
        this.PromptYesNo = (title, message) =>
        {
            this.log.AddUserMessage("Asked [" + title + "]: " + message);
            this.log.AddUserMessage("Answered no: there is no dialog to ask with.");
            return Task.FromResult(false);
        };

        // With no dialog to choose a new save path, a save that fails cannot be retried elsewhere: the read still
        // succeeded, and the manager reports the save as cancelled.
        this.PickSavePath = () => Task.FromResult<string?>(null);

        this.OnConnectionChanged();
        this.RefreshFiles();
    }

    /// <summary>
    /// Runs an action on the UI thread (the managers ask for one to open dialogs). The page sets the Avalonia
    /// dispatcher; the tests leave the default, which runs the action inline.
    /// </summary>
    public Func<Action, Task> UiInvoke { get; set; } = action => { action(); return Task.CompletedTask; };

    /// <summary>
    /// Asks the person a yes/no question (the managers' confirmations, and this page's own before a write or a cancel).
    /// The page sets the dialog; the default answers no and says so, because guessing yes is not this app's place.
    /// </summary>
    public Func<string, string, Task<bool>> PromptYesNo { get; set; }

    /// <summary>Chooses a file to save to (the read's retry after a save failure). Null cancels the save.</summary>
    public Func<Task<string?>> PickSavePath { get; set; }

    // ── State ─────────────────────────────────────────────────────

    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    public partial bool Busy { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Read goes into the project's reads folder; write takes a file from the project.";

    // ── Progress (followed from the AppLog, marshalled by UiInvoke) ──

    [ObservableProperty]
    public partial string Activity { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double ProgressPercent { get; set; }

    [ObservableProperty]
    public partial bool ProgressVisible { get; set; }

    [ObservableProperty]
    public partial string TimeRemaining { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TransferRate { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RetryCount { get; set; } = string.Empty;

    // ── The project's files ───────────────────────────────────────

    public sealed record ProjectBin(string Path, string Name, string Folder);

    public System.Collections.ObjectModel.ObservableCollection<ProjectBin> ProjectFiles { get; } = new();

    [ObservableProperty]
    public partial ProjectBin? SelectedFile { get; set; }

    [ObservableProperty]
    public partial WriteChoice? SelectedWriteType { get; set; }

    public sealed record WriteChoice(WriteType Type, string Label);

    public IReadOnlyList<WriteChoice> WriteChoices { get; } = new[]
    {
        new WriteChoice(WriteType.Calibration, "Calibration only"),
        new WriteChoice(WriteType.Parameters, "Parameters only"),
        new WriteChoice(WriteType.OsPlusCalibrationPlusBoot, "Operating system + calibration + boot"),
        new WriteChoice(WriteType.Full, "Full flash (everything)"),
        new WriteChoice(WriteType.TestWrite, "Test write (rehearsal, nothing erased)"),
    };

    [ObservableProperty]
    public partial string LastReadFile { get; set; } = string.Empty;

    // ── The operation log ─────────────────────────────────────────

    /// <summary>How many lines the operation log keeps: a write can produce thousands, and only the recent ones matter.</summary>
    public const int OperationLogLines = 500;

    /// <summary>What the current operation is doing, as it does it - the engines' own messages, oldest at the top.</summary>
    public System.Collections.ObjectModel.ObservableCollection<OperationLogEntry> OperationLog { get; } = new();

    private void OnLogEntry(AppLog.Entry entry)
    {
        _ = this.UiInvoke(() =>
        {
            this.OperationLog.Add(new OperationLogEntry(entry.When, entry.IsDebug, entry.Message));
            while (this.OperationLog.Count > OperationLogLines)
            {
                this.OperationLog.RemoveAt(0);
            }
        });
    }

    /// <summary>Empty the operation log, so a new operation's view starts clean.</summary>
    internal void BeginOperationLog() => this.OperationLog.Clear();

    // ── Ready states, for the buttons ─────────────────────────────

    [ObservableProperty]
    public partial bool ReadReady { get; set; }

    [ObservableProperty]
    public partial bool VerifyReady { get; set; }

    [ObservableProperty]
    public partial bool WriteReady { get; set; }

    [ObservableProperty]
    public partial bool CheckReady { get; set; }

    partial void OnBusyChanged(bool value) => this.RefreshReadyStates();

    partial void OnSelectedFileChanged(ProjectBin? value) => this.RefreshReadyStates();

    partial void OnSelectedWriteTypeChanged(WriteChoice? value) => this.RefreshReadyStates();

    // ── Read ──────────────────────────────────────────────────────

    [RelayCommand]
    private async Task ReadAsync()
    {
        if (this.Busy || !this.connection.IsConnected)
        {
            return;
        }

        if (this.projects.Project is not { } project)
        {
            this.Status = "Open a project first: reads go into its reads folder.";
            return;
        }

        this.Status = "Reading the PCM... progress is shown above; Cancel stops it.";    // not the last operation's result
        this.Busy = true;
        CancellationTokenSource cts = new CancellationTokenSource();
        this.cancellation = cts;
        try
        {
            this.BeginOperationLog();    // the log shows what this operation is doing, from the top
            string path = Path.Combine(project.ReadsFolder, "PCM_Read_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".bin");

            // A read cannot change what is in the PCM, so logging resumes by itself afterwards.
            using (IDisposable lease = await this.busLease.AcquireAsync("read", mayChangePcm: false))
            {
                using (new AwayMode())
                {
                    this.log.AddUserMessage("Reading the PCM to " + path);
                    ReadManager reader = new ReadManager(
                        this.log,
                        this.connection.Vehicle!,
                        this.UiInvoke,
                        this.PickSavePath,
                        () => Task.FromResult(PcmType.Undefined),    // detect the type automatically, as PCM Hammer does
                        this.AlertViaLog,
                        this.PromptYesNo,
                        cts.Token);

                    bool ok = await reader.Read(path);
                    this.LastReadFile = ok ? path : string.Empty;
                    this.Status = ok ? "Read completed: " + path : "Read failed or was cancelled.";
                }
            }

            this.RefreshFiles();
        }
        catch (Exception exception)
        {
            this.Status = "Read failed: " + exception.Message;
            this.log.AddDebugMessage(exception.ToString());
        }
        finally
        {
            this.Busy = false;
            this.cancellation = null;
            this.log.StatusUpdateReset();
        }
    }

    // ── Verify ────────────────────────────────────────────────────

    [RelayCommand]
    private async Task VerifyAsync()
    {
        if (this.Busy || !this.connection.IsConnected || this.SelectedFile == null)
        {
            return;
        }

        this.Status = "Comparing the file with the PCM... progress is shown above; Cancel stops it.";
        this.Busy = true;
        CancellationTokenSource cts = new CancellationTokenSource();
        this.cancellation = cts;
        try
        {
            this.BeginOperationLog();
            // A comparison only reads, so logging resumes afterwards.
            using (IDisposable lease = await this.busLease.AcquireAsync("verify", mayChangePcm: false))
            {
                using (new AwayMode())
                {
                    this.log.AddUserMessage("Comparing " + this.SelectedFile.Path + " with the PCM");
                    WriteManager writer = new WriteManager(
                        this.log,
                        this.connection.Vehicle!,
                        WriteType.Compare,
                        this.AlertViaLog,
                        this.PromptYesNo,
                        cts.Token);

                    bool ok = await writer.Write(this.SelectedFile.Path);
                    this.Status = ok
                        ? "Comparison complete: the file matches the PCM."
                        : "Comparison found differences, failed, or was cancelled.";
                }
            }
        }
        catch (Exception exception)
        {
            this.Status = "Verify failed: " + exception.Message;
            this.log.AddDebugMessage(exception.ToString());
        }
        finally
        {
            this.Busy = false;
            this.cancellation = null;
            this.log.StatusUpdateReset();
        }
    }

    // ── Write ─────────────────────────────────────────────────────

    [RelayCommand]
    private async Task WriteAsync()
    {
        if (this.Busy || !this.connection.IsConnected || this.SelectedFile == null || this.SelectedWriteType == null)
        {
            return;
        }

        // PCM Hammer's own interface asks this before every write; so does this one.
        if (!await this.PromptYesNo(
                "Ready to write?",
                "Has the PCM been powered on for at least 10 seconds? Writing to a PCM that has just powered up can leave " +
                "it needing its fuse pulled to recover."))
        {
            this.Status = "Write cancelled.";
            return;
        }

        WriteChoice choice = this.SelectedWriteType;
        this.Status = "Writing (" + choice.Label + ")... progress is shown above; Cancel stops it.";    // replaces an earlier "Write cancelled."
        this.Busy = true;
        CancellationTokenSource cts = new CancellationTokenSource();
        this.cancellation = cts;
        try
        {
            this.BeginOperationLog();
            // A write may change what is in the PCM (the operating system included), so this lease tells the Log page to
            // rebuild rather than resume.
            using (IDisposable lease = await this.busLease.AcquireAsync("write", mayChangePcm: true))
            {
                using (new AwayMode())
                {
                    this.log.AddUserMessage("Writing " + choice.Label + " from " + this.SelectedFile.Path + " to the PCM");
                    WriteManager writer = new WriteManager(
                        this.log,
                        this.connection.Vehicle!,
                        choice.Type,
                        this.AlertViaLog,
                        this.PromptYesNo,
                        cts.Token);

                    bool ok = await writer.Write(this.SelectedFile.Path);
                    this.Status = ok ? "Write completed." : "Write failed or was cancelled.";
                }
            }
        }
        catch (Exception exception)
        {
            this.Status = "Write failed: " + exception.Message;
            this.log.AddDebugMessage(exception.ToString());
        }
        finally
        {
            this.Busy = false;
            this.cancellation = null;
            this.log.StatusUpdateReset();
        }
    }

    /// <summary>Ask before cancelling: a cancelled flash is not always a harmless one.</summary>
    [RelayCommand]
    private async Task CancelAsync()
    {
        if (this.cancellation == null || !this.Busy)
        {
            return;
        }

        if (!await this.PromptYesNo(
                "Cancel the operation?",
                "Cancelling now can leave the PCM in a state that is hard to recover from. Are you sure?"))
        {
            this.Status = "Continuing the operation.";
            return;
        }

        this.cancellation.Cancel();
        this.Status = "Cancellation requested; the operation stops at its next safe point...";
    }

    // ── File checksum check (no bus needed) ───────────────────────

    [RelayCommand]
    private async Task CheckChecksumsAsync()
    {
        if (this.Busy || this.SelectedFile == null)
        {
            return;
        }

        string path = this.SelectedFile.Path;
        this.Busy = true;
        try
        {
            string verdict = await Task.Run(async () =>
            {
                byte[] image = await File.ReadAllBytesAsync(path);
                FileValidator validator = new FileValidator(image, this.log);
                if (validator.IdentifyAndValidate())
                {
                    return "All checksums are valid: this file is safe to write.";
                }

                return "This file failed validation, or its format is unknown to PCM Hammer. It would render the PCM unusable.";
            });

            this.Status = Path.GetFileName(path) + ": " + verdict;
            this.log.AddUserMessage(verdict);
        }
        catch (Exception exception)
        {
            this.Status = "Unable to read the file: " + exception.Message;
        }
        finally
        {
            this.Busy = false;
        }
    }

    // ── File list ─────────────────────────────────────────────────

    // ── A file from anywhere ──────────────────────────────────────
    // A write often takes a file that is not in the project: an operating system downloaded for an OS change, another
    // vehicle's tune. It is used where it is (nothing is copied), and the same checks apply to it as to any file.

    /// <summary>
    /// Chooses a BIN or PHZ from anywhere on the computer, starting in the folder given (null: the dialog's own choice).
    /// The page sets the file dialog; without one, nothing can be browsed.
    /// </summary>
    public Func<string?, Task<string?>> PickBinFile { get; set; } = _ => Task.FromResult<string?>(null);

    // Files chosen with Browse stay in the list for this run, though they are outside the project.
    private readonly List<string> browsedFiles = new List<string>();
    private string? lastBrowsedFolder;

    /// <summary>Choose a file from anywhere to verify or write.</summary>
    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (this.Busy)
        {
            return;
        }

        // Start where the person last looked; the first time, in the project's saved tunes (or the project itself).
        string? start = this.lastBrowsedFolder ?? this.projects.Project?.EditsFolder ?? this.projects.Project?.ProjectFolder;
        string? path = await this.PickBinFile(start);
        if (!string.IsNullOrWhiteSpace(path))
        {
            this.UseFile(path);
        }
    }

    /// <summary>Put a file from anywhere in the list and select it. It is written from where it is, not copied into the project.</summary>
    public void UseFile(string path)
    {
        if (!File.Exists(path))
        {
            this.Status = "That file is not there: " + path;
            return;
        }

        string full = Path.GetFullPath(path);
        if (!this.browsedFiles.Any(f => string.Equals(f, full, StringComparison.OrdinalIgnoreCase)))
        {
            this.browsedFiles.Add(full);
        }

        this.lastBrowsedFolder = Path.GetDirectoryName(full);
        this.RefreshFiles();
        if (this.ProjectFiles.FirstOrDefault(f => string.Equals(f.Path, full, StringComparison.OrdinalIgnoreCase)) is { } file)
        {
            this.SelectedFile = file;
            this.Status = "Using " + file.Name + " from " + (file.Folder == ElsewhereLabel ? this.lastBrowsedFolder : "the project's " + file.Folder + " folder") +
                          ". It is used where it is; nothing is copied. Check file checksums, then choose how to write it.";
        }
    }

    /// <summary>What the list says about a file outside the project.</summary>
    public const string ElsewhereLabel = "elsewhere";

    /// <summary>
    /// Every BIN or package in the open project (saved tunes, reads, and anything loose in the folder), then any chosen with
    /// Browse, newest first. With no project open, only the files chosen with Browse.
    /// </summary>
    [RelayCommand]
    private void RefreshFiles()
    {
        this.ProjectFiles.Clear();

        List<ProjectBin> files = new List<ProjectBin>();
        if (this.projects.Project is { } project)
        {
            foreach ((string folder, string label) in new[]
                     {
                         (project.EditsFolder, "edits"),
                         (project.ReadsFolder, "reads"),
                         (project.ProjectFolder, "project"),
                     })
            {
                if (!Directory.Exists(folder))
                {
                    continue;
                }

                foreach (string file in Directory.GetFiles(folder))
                {
                    if (file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) ||
                        file.EndsWith(".phz", StringComparison.OrdinalIgnoreCase))
                    {
                        files.Add(new ProjectBin(file, Path.GetFileName(file), label));
                    }
                }
            }
        }

        // The files chosen with Browse (one that is also in the project is listed once, under the project's name for it).
        foreach (string browsed in this.browsedFiles)
        {
            if (File.Exists(browsed) && !files.Any(f => string.Equals(f.Path, browsed, StringComparison.OrdinalIgnoreCase)))
            {
                files.Add(new ProjectBin(browsed, Path.GetFileName(browsed), ElsewhereLabel));
            }
        }

        foreach (ProjectBin file in files.OrderByDescending(f => File.GetLastWriteTime(f.Path)))
        {
            this.ProjectFiles.Add(file);
        }

        if (this.SelectedFile != null && this.ProjectFiles.FirstOrDefault(f => f.Path == this.SelectedFile.Path) is { } still)
        {
            this.SelectedFile = still;    // same file, new instance after the clear
        }
        else if (this.SelectedFile != null)
        {
            this.SelectedFile = null;    // the selected file is gone from the project
        }

        this.RefreshReadyStates();
    }

    // ── Following the services and the log ────────────────────────

    private void OnConnectionChanged()
    {
        this.IsConnected = this.connection.IsConnected;
        this.RefreshReadyStates();
    }

    private void OnProjectsChanged() => this.RefreshFiles();

    /// <summary>
    /// The Tune page saved a BIN and it passed the checksum check: select it for writing. Refreshes the file list first,
    /// so a file saved after the page was built is in it.
    /// </summary>
    public void HandOffBin(string path)
    {
        this.RefreshFiles();
        if (this.ProjectFiles.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)) is { } file)
        {
            this.SelectedFile = file;
            this.Status = "The Tune page handed over " + file.Name + ". Choose the write type, then Write.";
        }
        else
        {
            this.Status = "The Tune page sent " + System.IO.Path.GetFileName(path) +
                          ", but it is not in the open project's folders, so it cannot be written from here.";
        }
    }

    private void OnLogStatusChanged()
    {
        _ = this.UiInvoke(() =>
        {
            this.Activity = this.log.Activity;
            this.ProgressPercent = this.log.ProgressPercent;
            this.ProgressVisible = this.log.ProgressVisible;
            this.TimeRemaining = this.log.TimeRemaining;
            this.TransferRate = this.log.TransferRate;
            this.RetryCount = this.log.RetryCount;
        });
    }

    private Task AlertViaLog(string title, string message)
    {
        this.log.AddUserMessage("ALERT [" + title + "]: " + message);
        return Task.CompletedTask;
    }

    private void RefreshReadyStates()
    {
        bool connectedAndIdle = this.IsConnected && !this.Busy;
        this.ReadReady = connectedAndIdle && this.projects.Project != null;
        this.VerifyReady = connectedAndIdle && this.SelectedFile != null;
        this.WriteReady = connectedAndIdle && this.SelectedFile != null && this.SelectedWriteType != null;
        this.CheckReady = !this.Busy && this.SelectedFile != null;
    }
}
