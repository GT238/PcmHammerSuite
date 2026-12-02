using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using PcmSuite.App.Pages.Log;
using PcmSuite.App.Services;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The Log page itself, shown in a headless window: the legend sits in its own band above the chart (not painted over the
/// traces), arranged in columns of up to five entries.
/// </summary>
[Collection("scratch folders")]
public class LogPageTests : IDisposable
{
    private readonly string? oldData;
    private readonly string? oldDocs;

    public LogPageTests()
    {
        this.oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        this.oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        string scratch = Path.Combine(Path.GetTempPath(), "PcmSuiteAppTests", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", Path.Combine(scratch, "data"));
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", Path.Combine(scratch, "docs"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.oldDocs);
    }

    [Fact]
    public async Task TheLegend_SitsAboveTheChart()
    {
        (AppLog _, LogViewModel viewModel) = await LogViewModelTests.ConnectedAndPrepared();

        (double LegendBottom, double ChartTop, int LegendRows) shown = HeadlessUi.Session.Dispatch(
            () =>
            {
                LogPage page = new LogPage { DataContext = viewModel };
                Window window = new Window { Content = page, Width = 1200, Height = 900 };
                window.Show();
                window.UpdateLayout();    // a real layout pass, so positions mean something

                ItemsControl legend = page.GetLogicalDescendants().OfType<ItemsControl>()
                    .First(control => control.Name == "Legend");
                StripChart chart = page.GetLogicalDescendants().OfType<StripChart>().Single();

                // Both in the page's own coordinates: the legend's bottom edge and the chart's top edge.
                double legendBottom = legend.TranslatePoint(new Avalonia.Point(0, legend.Bounds.Height), page)!.Value.Y;
                double chartTop = chart.TranslatePoint(new Avalonia.Point(0, 0), page)!.Value.Y;

                // Up to five entries per column, as many columns as there are traces.
                int legendRows = (legend.ItemsPanelRoot as UniformGrid)?.Rows ?? 0;

                window.Close();
                return (legendBottom, chartTop, legendRows);
            },
            CancellationToken.None).GetAwaiter().GetResult();

        Assert.True(viewModel.VisibleSeries.Count > 0, "the default profile did not tick anything");
        Assert.True(shown.LegendBottom <= shown.ChartTop + 0.5,
            "the legend must sit above the chart, not over the traces");
        Assert.Equal(5, shown.LegendRows);    // five entries per column
    }
}
