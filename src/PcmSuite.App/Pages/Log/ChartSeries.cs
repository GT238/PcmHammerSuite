using System;
using System.Collections.Generic;

namespace PcmSuite.App.Pages.Log;

/// <summary>
/// One plotted parameter on the strip chart: a name, a colour, and a ring of recent readings. Points older than
/// <see cref="WindowSeconds"/> fall off the front, so the chart shows the recent past sliding by.
/// </summary>
public sealed class ChartSeries
{
    private readonly List<(DateTime When, double Value)> points = new List<(DateTime, double)>();

    public ChartSeries(string parameterId, string name, string colour, double windowSeconds)
    {
        this.ParameterId = parameterId;
        this.Name = name;
        this.Colour = colour;
        this.WindowSeconds = windowSeconds;
    }

    /// <summary>The parameter this trace logs, so a hidden trace can be recognised again after a rebuild.</summary>
    public string ParameterId { get; }

    public string Name { get; }

    /// <summary>A colour that reads well on a dark chart, as hex ("#FFB000").</summary>
    public string Colour { get; }

    public double WindowSeconds { get; }

    /// <summary>Whether this trace is drawn. Hiding it is display only: it is still logged and keeps its points.</summary>
    public bool Visible { get; set; } = true;

    public IReadOnlyList<(DateTime When, double Value)> Points => this.points;

    public double Latest { get; private set; }

    public int Count => this.points.Count;

    public void Push(DateTime when, double value)
    {
        this.Latest = value;
        this.points.Add((when, value));
        DateTime cutoff = when - TimeSpan.FromSeconds(this.WindowSeconds);
        while (this.points.Count > 0 && this.points[0].When < cutoff)
        {
            this.points.RemoveAt(0);
        }
    }

    public void Clear() => this.points.Clear();
}
