using CommunityToolkit.Mvvm.ComponentModel;
using PcmHacking;

namespace PcmSuite.App.Pages.Log;

/// <summary>
/// One row in the parameter list: a PID the connected PCM supports, with whether it is logged (<see cref="Enabled"/>),
/// whether it is charted (<see cref="Zoom"/>), and which units it is logged in. Turned into the shared
/// <see cref="LogColumn"/> the logging engine consumes, so the heavy lifting stays in PcmLibrary. The <see cref="Value"/>
/// is the live reading, filled in as rows arrive.
/// </summary>
public sealed partial class ParameterRow : ObservableObject
{
    private readonly List<Conversion> conversions;

    public ParameterRow(Parameter parameter)
    {
        this.Parameter = parameter;
        this.conversions = parameter.Conversions?.ToList() ?? new List<Conversion>();
        this.UnitOptions = this.conversions.Select(c => c.Units).ToList();
        this.SelectedUnit = this.UnitOptions.FirstOrDefault() ?? string.Empty;
    }

    public Parameter Parameter { get; }

    public string Id => this.Parameter.Id;

    public string Name => this.Parameter.Name;

    /// <summary>The units this parameter's conversions offer, for the units dropdown.</summary>
    public IReadOnlyList<string> UnitOptions { get; }

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    public partial bool Zoom { get; set; }

    [ObservableProperty]
    public partial string SelectedUnit { get; set; }

    private bool matchesFilter = true;
    /// <summary>False while the search box hides this row.</summary>
    public bool MatchesFilter { get => this.matchesFilter; set => this.SetProperty(ref this.matchesFilter, value); }

    private string value = "--";
    /// <summary>The live reading, updated as rows arrive from the PCM.</summary>
    public string Value { get => this.value; set => this.SetProperty(ref this.value, value); }

    /// <summary>The conversion for the chosen units (falls back to the first the parameter offers).</summary>
    public Conversion? SelectedConversion =>
        this.conversions.FirstOrDefault(c => c.Units == this.SelectedUnit) ?? this.conversions.FirstOrDefault();

    /// <summary>Turn an enabled row into the shared LogColumn the logging engine consumes.</summary>
    public LogColumn? ToColumn()
    {
        Conversion? conversion = this.SelectedConversion;
        return conversion == null ? null : new LogColumn(this.Parameter, conversion, this.Zoom);
    }
}
