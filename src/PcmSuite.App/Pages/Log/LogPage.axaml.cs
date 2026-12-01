using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PcmSuite.App.Services;

namespace PcmSuite.App.Pages.Log;

/// <summary>
/// The Log page's view: the decisions live in <see cref="LogViewModel"/> (which outlives the page, so logging keeps
/// running when another page is showing). This wires the strip chart to the view model's charted series and repaints it
/// whenever new points arrive.
/// </summary>
public partial class LogPage : UserControl
{
    public LogPage()
    {
        this.InitializeComponent();
        this.DataContextChanged += (_, _) => this.WireChart();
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

    private void WireChart()
    {
        if (this.DataContext is not LogViewModel viewModel)
        {
            return;
        }

        this.Chart.Series = viewModel.ChartedSeries;

        viewModel.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(LogViewModel.ChartedSeries))
            {
                this.Chart.Series = viewModel.ChartedSeries;
                this.Chart.InvalidateVisual();
            }
        };

        viewModel.ChartUpdated += () => this.Chart.InvalidateVisual();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        // The view is going away (another page selected); logging itself keeps running in the view model.
        base.OnUnloaded(e);
    }
}

