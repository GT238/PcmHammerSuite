using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PcmSuite.App.Pages.Log;

/// <summary>
/// One plotted parameter on the strip chart: a name, a colour, and a ring of recent readings. Points older than
/// <see cref="WindowSeconds"/> fall off the front, so the chart shows the recent past sliding by. It notifies the legend
/// (which sits above the chart) when a new reading arrives.
/// </summary>
public sealed class ChartSeries : ObservableObject
{
    private readonly List<(DateTime When, double Value)> points = new List<(DateTime, double)>();
    private readonly IBrush swatch;
    private double latest;

    public ChartSeries(string parameterId, string name, string colour, double windowSeconds)
    {
        this.ParameterId = parameterId;
        this.Name = name;
        this.Colour = colour;
        this.WindowSeconds = windowSeconds;
        this.swatch = Color.TryParse(colour, out Color parsed)
            ? new SolidColorBrush(parsed)
            : new SolidColorBrush(Colors.Gray);
    }

    /// <summary>The parameter this trace logs, so a hidden trace can be recognised again after a rebuild.</summary>
    public string ParameterId { get; }

    public string Name { get; }

    /// <summary>A colour that reads well on a dark chart, as hex ("#FFB000").</summary>
    public string Colour { get; }

    /// <summary>The same colour as a brush, for the legend's swatch.</summary>
    public IBrush Swatch => this.swatch;

    public double WindowSeconds { get; }

    /// <summary>Whether this trace is drawn. Hiding it is display only: it is still logged and keeps its points.</summary>
    public bool Visible { get; set; } = true;

    public IReadOnlyList<(DateTime When, double Value)> Points => this.points;

    public double Latest => this.latest;

    /// <summary>The newest reading as the legend shows it, or "--" before the first one.</summary>
    public string ValueText => this.points.Count == 0
        ? "--"
        : this.latest.ToString("0.##", CultureInfo.CurrentCulture);

    public int Count => this.points.Count;

    public void Push(DateTime when, double value)
    {
        this.latest = value;
        this.points.Add((when, value));
        DateTime cutoff = when - TimeSpan.FromSeconds(this.WindowSeconds);
        while (this.points.Count > 0 && this.points[0].When < cutoff)
        {
            this.points.RemoveAt(0);
        }

        this.OnPropertyChanged(nameof(this.Latest));
        this.OnPropertyChanged(nameof(this.ValueText));
    }

    public void Clear()
    {
        this.points.Clear();
        this.latest = 0;
        this.OnPropertyChanged(nameof(this.Latest));
        this.OnPropertyChanged(nameof(this.ValueText));
    }
}
