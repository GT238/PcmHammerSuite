using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PcmSuite.App.Pages.Log;

/// <summary>
/// A minimal strip chart: the charted series drawn as polylines over a sliding time window, auto-scaled to what is on
/// screen, with the newest value of each series shown beside it. Deliberately hand-drawn (a custom control drawing into
/// the render pass) rather than a charting package, so the app carries no new dependency; it is a scope trace, not an
/// analysis tool.
/// </summary>
public class StripChart : Control
{
    private static readonly Brush BackgroundBrush = new SolidColorBrush(Color.FromRgb(0x1B, 0x1E, 0x24));
    private static readonly Brush GridBrush = new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80));
    private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0xC0, 0xC8, 0xD0));
    private const double LeftMargin = 44;
    private const double BottomMargin = 16;

    /// <summary>The series to draw. Replaced wholesale when the charted parameters change.</summary>
    public IReadOnlyList<ChartSeries>? Series { get; set; }

    public override void Render(DrawingContext context)
    {
        double width = this.Bounds.Width;
        double height = this.Bounds.Height;
        context.FillRectangle(BackgroundBrush, new Rect(0, 0, width, height));

        if (width < LeftMargin + 20 || height < BottomMargin + 10)
        {
            return;
        }

        double plotWidth = width - LeftMargin - 6;
        double plotHeight = height - BottomMargin - 6;
        double plotTop = 6;
        double plotLeft = LeftMargin;

        IReadOnlyList<ChartSeries> series = this.Series ?? Array.Empty<ChartSeries>();
        double low = double.MaxValue;
        double high = double.MinValue;
        DateTime newest = DateTime.MinValue;
        foreach (ChartSeries one in series)
        {
            foreach ((DateTime when, double value) in one.Points)
            {
                low = Math.Min(low, value);
                high = Math.Max(high, value);
                newest = newest < when ? when : newest;
            }
        }

        // A window with no data, or a flat window: draw the frame and leave it clean.
        if (series.Count == 0 || newest == DateTime.MinValue || high - low < double.Epsilon)
        {
            DrawFrame(context, plotLeft, plotTop, plotWidth, plotHeight);
            return;
        }

        double span = high - low;
        low -= span * 0.1;
        high += span * 0.1;

        DrawFrame(context, plotLeft, plotTop, plotWidth, plotHeight);

        DateTime windowStart = newest - TimeSpan.FromSeconds(series[0].WindowSeconds);
        FormattedText labelText = MakeText(high.ToString("0.##"));
        context.DrawText(labelText, new Point(2, plotTop - 2));
        FormattedText lowText = MakeText(low.ToString("0.##"));
        context.DrawText(lowText, new Point(2, plotTop + plotHeight - lowText.Height + 2));

        for (int index = 0; index < series.Count; index++)
        {
            ChartSeries one = series[index];
            if (one.Points.Count < 2)
            {
                continue;
            }

            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext pen = geometry.Open())
            {
                bool started = false;
                foreach ((DateTime when, double value) in one.Points)
                {
                    double x = plotLeft + (when - windowStart).TotalSeconds / one.WindowSeconds * plotWidth;
                    double y = plotTop + (1 - (value - low) / (high - low)) * plotHeight;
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

            Pen linePen = new Pen(MakeBrush(one.Colour), 1.4);
            context.DrawGeometry(null, linePen, geometry);

            FormattedText seriesLabel = MakeText(one.Latest.ToString("0.##"), MakeBrush(one.Colour));
            context.DrawText(seriesLabel, new Point(plotLeft + 6, plotTop + 6 + 14 * index));
        }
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

    private static FormattedText MakeText(string text) => MakeText(text, TextBrush);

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
