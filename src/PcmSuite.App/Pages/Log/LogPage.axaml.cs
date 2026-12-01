using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PcmSuite.App.Pages.ReadWrite;

namespace PcmSuite.App.Pages.Log;

/// <summary>
/// The Log page's view: the decisions live in <see cref="LogViewModel"/> (which outlives the page, so logging keeps
/// running when another page is showing). This supplies the things only a view can - marshal to the UI thread, show the
/// yes/no dialog - and wires the strip chart to the view model's charted series, repainting it when points arrive.
/// </summary>
public partial class LogPage : UserControl
{
    private LogViewModel? wiredModel;
    private PropertyChangedEventHandler? modelChanged;
    private Action? chartUpdated;

    public LogPage()
    {
        this.InitializeComponent();
        this.Chart.TraceVisibilityChanged += this.OnTraceVisibilityChanged;
        this.DataContextChanged += (_, _) => this.WireHooks();
    }

    /// <summary>The chart's menu hid or showed a trace: remember it, so a rebuilt chart keeps the choice.</summary>
    private void OnTraceVisibilityChanged(ChartSeries trace)
    {
        if (this.DataContext is LogViewModel viewModel)
        {
            viewModel.SetTraceVisible(trace.ParameterId, trace.Visible);
        }
    }

    /// <summary>The view model this page shows.</summary>
    public LogViewModel ViewModel => (LogViewModel)this.DataContext!;

    /// <summary>Clicking a parameter's name ticks it for logging (the checkbox remains for the other direction).</summary>
    private void OnParameterNameTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as TextBlock)?.DataContext is ParameterRow row)
        {
            row.Enabled = !row.Enabled;
            e.Handled = true;
        }
    }

    private void WireHooks()
    {
        if (this.DataContext is not LogViewModel viewModel)
        {
            return;
        }

        // Rows arrive from the logging loop's background thread: the values must change on the UI thread, or the
        // bindings and the chart are touched from the wrong thread (and the loop dies on its first row).
        viewModel.UiInvoke = action => Dispatcher.UIThread.InvokeAsync(action).GetTask();

        // Clearing trouble codes asks first; the page is the only place that can show a window.
        viewModel.PromptYesNo = async (title, message) =>
        {
            Window? window = TopLevel.GetTopLevel(this) as Window;
            if (window == null)
            {
                return false;
            }

            QuestionWindow question = new QuestionWindow(title, message);
            return await question.ShowDialog<bool>(window);
        };

        if (this.wiredModel == viewModel)
        {
            return;
        }

        this.UnwireChart();

        this.wiredModel = viewModel;
        this.Chart.Series = viewModel.ChartedSeries;

        this.modelChanged = (_, change) =>
        {
            if (change.PropertyName == nameof(LogViewModel.ChartedSeries))
            {
                this.Chart.Series = viewModel.ChartedSeries;
                this.Chart.InvalidateVisual();
            }
        };

        this.chartUpdated = () => this.Chart.InvalidateVisual();

        viewModel.PropertyChanged += this.modelChanged;
        viewModel.ChartUpdated += this.chartUpdated;
    }

    private void UnwireChart()
    {
        if (this.wiredModel != null && this.modelChanged != null)
        {
            this.wiredModel.PropertyChanged -= this.modelChanged;
        }

        if (this.wiredModel != null && this.chartUpdated != null)
        {
            this.wiredModel.ChartUpdated -= this.chartUpdated;
        }

        this.wiredModel = null;
        this.modelChanged = null;
        this.chartUpdated = null;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        // The view is going away (another page selected); logging itself keeps running in the view model. Stop listening
        // to it, or every visit would leave another handler repainting a chart that is no longer on screen.
        this.UnwireChart();
        base.OnUnloaded(e);
    }
}
