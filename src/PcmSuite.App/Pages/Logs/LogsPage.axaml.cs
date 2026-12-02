using Avalonia.Controls;
using Avalonia.Threading;
using PcmSuite.App.Pages.Logs;

namespace PcmSuite.App.Pages.Logs;

/// <summary>The Logs page's view: engine messages can arrive on any thread, so they land here on the UI thread.</summary>
public partial class LogsPage : UserControl
{
    public LogsPage()
    {
        this.InitializeComponent();
        this.DataContextChanged += (_, _) =>
        {
            if (this.DataContext is LogsViewModel viewModel)
            {
                viewModel.UiInvoke = action => Dispatcher.UIThread.InvokeAsync(action).GetTask();
            }
        };
    }
}
