using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace PcmSuite.App.Pages.Log;

/// <summary>
/// A minimal strip chart: each logged parameter drawn as a polyline over a sliding time window. Each trace is scaled to
/// its own range over the window, so a coolant temperature and an engine speed can share one chart without flattening
/// each other. The legend is a separate list above the chart (see LogPage.axaml), so the plot keeps its whole height.
/// Deliberately hand-drawn (a custom control drawing into the render pass) rather than a charting package, so the app
/// carries no new dependency; it is a scope trace, not an analysis tool. Clicking the chart lists the traces with a tick
/// beside the shown ones, so one can be hidden from the drawing without stopping it being logged.
/// </summary>
public class StripChart : Control
{
    private static readonly Brush BackgroundBrush = new SolidColorBrush(Color.FromRgb(0x1B, 0x1E, 0x24));
    private static readonly Brush GridBrush = new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80));
    private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0xC0, 0xC8, 0xD0));
    private static readonly Brush HintBrush = new SolidColorBrush(Color.FromRgb(0x80, 0x8A, 0x96));
    private const double LeftMargin = 12;
    private const double BottomMargin = 16;

    /// <summary>The series to draw. Replaced wholesale when the logged parameters change.</summary>
    public IReadOnlyList<ChartSeries>? Series { get; set; }

    /// <summary>A trace was shown or hidden from the chart's menu; the view model remembers it across rebuilds.</summary>
    public event Action<ChartSeries>? TraceVisibilityChanged;

    public override void Render(DrawingContext context)
    {
        double width = this.Bounds.Width;
        double height = this.Bounds.Height;
        context.FillRectangle(BackgroundBrush, new Rect(0, 0, width, height));

        if (width < 60 || height < 40)
        {
            return;
        }

        double plotLeft = LeftMargin;
        double plotTop = 6;
        double plotWidth = width - LeftMargin - 6;
        double plotHeight = height - BottomMargin - 6;

        DrawFrame(context, plotLeft, plotTop, plotWidth, plotHeight);

        IReadOnlyList<ChartSeries> series = this.Series ?? Array.Empty<ChartSeries>();
        if (series.Count == 0)
        {
            DrawHint(context, "Tick some parameters to trace them here.", plotLeft, plotTop, plotHeight);
            return;
        }

        List<ChartSeries> drawn = series.Where(one => one.Visible).ToList();
        if (drawn.Count == 0)
        {
            DrawHint(context, "Every trace is hidden. Click the chart to show them again.", plotLeft, plotTop, plotHeight);
            return;
        }

        DateTime newest = drawn.SelectMany(one => one.Points).Select(point => point.When).DefaultIfEmpty(DateTime.MinValue).Max();
        if (newest == DateTime.MinValue)
        {
            DrawHint(context, "Waiting for the first reading...", plotLeft, plotTop, plotHeight);
            return;
        }

        double windowSeconds = drawn.Max(one => one.WindowSeconds);
        DateTime windowStart = newest - TimeSpan.FromSeconds(windowSeconds);
        DateTime windowEnd = newest;
        if (windowEnd <= windowStart)
        {
            windowEnd = windowStart + TimeSpan.FromSeconds(1);
        }

        // Traces first, each one scaled to its own range over the visible window.
        foreach (ChartSeries one in drawn)
        {
            List<(DateTime When, double Value)> points = one.Points
                .Where(point => point.When >= windowStart)
                .ToList();
            if (points.Count < 2)
            {
                continue;
            }

            double low = points.Min(point => point.Value);
            double high = points.Max(point => point.Value);
            double span = high - low;
            if (span < 1e-9)
            {
                // A flat trace: draw it through the middle rather than off the top or bottom.
                low -= 0.5;
                high += 0.5;
                span = 1;
            }

            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext pen = geometry.Open())
            {
                bool started = false;
                foreach ((DateTime when, double value) in points)
                {
                    double x = plotLeft + (when - windowStart).TotalSeconds / windowSeconds * plotWidth;
                    double y = plotTop + (1 - (value - low) / span) * plotHeight;
                    if (!started)
                    {
                        pen.BeginFigure(new Point(x, y), isFilled: false);
                        started = true;
                    }
                    else
                    {
                        pen.LineTo(new Point(x, y));
                    }
                }

                pen.EndFigure(false);
            }

            context.DrawGeometry(null, new Pen(MakeBrush(one.Colour), 1.4), geometry);
        }

        int hidden = series.Count - drawn.Count;
        if (hidden > 0)
        {
            string note = hidden == 1 ? "1 trace hidden" : hidden + " traces hidden";
            context.DrawText(
                MakeText(note + " - click the chart", HintBrush),
                new Point(plotLeft + 8, plotTop + plotHeight + 2));
        }
    }

    /// <summary>The menu of traces: a tick beside each shown one; clicking a name shows or hides it.</summary>
    private void ShowTraceMenu()
    {
        IReadOnlyList<ChartSeries> series = this.Series ?? Array.Empty<ChartSeries>();
        if (series.Count == 0)
        {
            return;
        }

        MenuFlyout menu = new();
        foreach (ChartSeries one in series)
        {
            ChartSeries trace = one;
            MenuItem item = new() { Header = trace.Name, StaysOpenOnClick = true };
            SetTraceIcon(item, trace);
            item.Click += (_, _) =>
            {
                trace.Visible = !trace.Visible;
                SetTraceIcon(item, trace);
                this.InvalidateVisual();
                this.TraceVisibilityChanged?.Invoke(trace);
            };
            menu.Items.Add(item);
        }

        if (series.Any(one => !one.Visible))
        {
            menu.Items.Add(new Separator());
            MenuItem showAll = new() { Header = "Show every trace" };
            showAll.Click += (_, _) =>
            {
                foreach (ChartSeries trace in series)
                {
                    if (!trace.Visible)
                    {
                        trace.Visible = true;
                        this.TraceVisibilityChanged?.Invoke(trace);
                    }
                }

                this.InvalidateVisual();
            };
            menu.Items.Add(showAll);
        }

        menu.ShowAt(this, showAtPointer: true);
    }

    private static void SetTraceIcon(MenuItem item, ChartSeries trace)
    {
        item.Icon = new TextBlock
        {
            Text = trace.Visible ? "\u2713" : string.Empty,
            Foreground = MakeBrush(trace.Colour),
        };
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        PointerPointProperties properties = e.GetCurrentPoint(this).Properties;
        if (properties.IsLeftButtonPressed || properties.IsRightButtonPressed)
        {
            this.ShowTraceMenu();
            e.Handled = true;
        }
    }

    private static void DrawHint(DrawingContext context, string text, double left, double top, double height)
    {
        FormattedText hint = MakeText(text, HintBrush);
        context.DrawText(hint, new Point(left + 8, top + height / 2 - hint.Height / 2));
    }

    private static void DrawFrame(DrawingContext context, double left, double top, double width, double height)
    {
        context.DrawRectangle(null, new Pen(GridBrush, 1), new Rect(left, top, width, height));
        for (int quarter = 1; quarter < 4; quarter++)
        {
            double y = top + height * quarter / 4;
            context.DrawLine(new Pen(GridBrush, 0.5), new Point(left, y), new Point(left + width, y));
        }
    }

    private static FormattedText MakeText(string text, IBrush brush) => new FormattedText(
        text,
        CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,
        Typeface.Default,
        11,
        brush);

    private static IBrush MakeBrush(string hex) =>
        Color.TryParse(hex, out Color colour) ? new SolidColorBrush(colour) : TextBrush;
}
