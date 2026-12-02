using System.Globalization;
using PcmSuite.App.Pages.Log;
using PcmSuite.Tune;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// Hands the Log page's live readings to the Tune page (the live cell on a 2D table). It only reads the Log page's
/// ticked rows - the same values its Live values pane shows - so the two pages stay decoupled and the Tune code never
/// sees the Logger.
/// </summary>
public sealed class LogLiveSource : ILiveSource
{
    private readonly LogViewModel log;

    public LogLiveSource(LogViewModel log) => this.log = log;

    public bool IsLive => this.log.IsLogging;

    public IReadOnlyList<LiveValue> Current()
    {
        List<LiveValue> values = new();
        foreach (ParameterRow row in this.log.LiveRows)
        {
            string text = (row.Value ?? string.Empty).Trim();
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ||
                double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out number))
            {
                values.Add(new LiveValue(row.Id, row.Name, row.SelectedUnit ?? string.Empty, number));
            }
        }

        return values;
    }
}
