using PcmSuite.App.Pages.Log;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The trace behind the Log page's legend: a new reading must reach the legend's bound value, so the numbers there move
/// with the chart rather than staying at "--".
/// </summary>
public class ChartSeriesTests
{
    [Fact]
    public void AReading_ReachesTheLegend()
    {
        ChartSeries series = new ChartSeries("EngineSpeed", "Engine Speed", "#FFB000", windowSeconds: 120);
        List<string?> changed = new();
        series.PropertyChanged += (_, change) => changed.Add(change.PropertyName);

        Assert.Equal("--", series.ValueText);

        series.Push(DateTime.Now, 812);

        Assert.Equal(812, series.Latest);
        Assert.Equal("812", series.ValueText);
        Assert.Contains(nameof(ChartSeries.Latest), changed);
        Assert.Contains(nameof(ChartSeries.ValueText), changed);
    }

    [Fact]
    public void PointsOlderThanTheWindow_FallOff()
    {
        ChartSeries series = new ChartSeries("EngineSpeed", "Engine Speed", "#FFB000", windowSeconds: 2);
        DateTime now = DateTime.Now;

        series.Push(now.AddSeconds(-10), 100);
        series.Push(now, 812);

        Assert.Equal(1, series.Count);
        Assert.Equal(812, series.Latest);
    }
}
