using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmSuite.App.Services;

namespace PcmSuite.App.Pages.Logs;

/// <summary>
/// The Logs page: everything the engines said while they worked - the user messages and, behind a toggle, the debug
/// detail. When something will not work, this is where the answer usually is.
/// </summary>
public partial class LogsViewModel : ObservableObject
{
    private readonly AppLog log;

    /// <summary>Runs an action on the UI thread; the page sets the dispatcher, the tests leave it inline.</summary>
    public Func<Action, Task> UiInvoke { get; set; } = action => { action(); return Task.CompletedTask; };

    public LogsViewModel(AppLog log)
    {
        this.log = log;
        this.log.EntryLogged += entry => _ = this.UiInvoke(this.RefreshLines);
        this.RefreshLines();
    }

    public ObservableCollection<string> Lines { get; } = new();

    [ObservableProperty]
    public partial bool ShowDebug { get; set; }

    partial void OnShowDebugChanged(bool value) => this.RefreshLines();

    [RelayCommand]
    private void Refresh() => this.RefreshLines();

    private void RefreshLines()
    {
        this.Lines.Clear();
        foreach (AppLog.Entry entry in this.log.Entries)
        {
            if (this.ShowDebug || !entry.IsDebug)
            {
                this.Lines.Add($"{entry.When:HH:mm:ss} {(entry.IsDebug ? "[debug] " : string.Empty)}{entry.Message}");
            }
        }
    }
}
