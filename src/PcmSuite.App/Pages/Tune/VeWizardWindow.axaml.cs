using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using PcmSuite.Tune;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// The VE wizard's form: load a log the Logger wrote, check the columns it guessed, set the target and the rules, and
/// calculate. The decisions are the engine's <see cref="VeWizardViewModel"/>; this window only moves the typed numbers
/// in and out of it.
/// </summary>
public partial class VeWizardWindow : Window
{
    private readonly VeWizardViewModel wizard;

    public VeWizardWindow(VeWizardViewModel wizard, IReadOnlyList<string> logFiles)
    {
        this.wizard = wizard;
        AvaloniaXamlLoader.Load(this);

        ComboBox files = this.FindControl<ComboBox>("LogFileList")!;
        foreach (string file in logFiles)
        {
            files.Items.Add(new LogFileChoice(file));
        }

        files.SelectedIndex = logFiles.Count - 1;    // newest first: start on the latest
        this.LogName.Text = wizard.LogName;
        this.Status.Text = wizard.Status;
        this.FindControl<TextBlock>("Summary")!.Text = wizard.TableName + " — " + wizard.Status;
    }

    private sealed record LogFileChoice(string Path)
    {
        public override string ToString() => System.IO.Path.GetFileName(this.Path);
    }

    private async void OnLoad(object? sender, RoutedEventArgs e)
    {
        if (this.FindControl<ComboBox>("LogFileList")!.SelectedItem is LogFileChoice choice)
        {
            await this.LoadLog(choice.Path);
        }
    }

    /// <summary>Load the chosen log and fill the pickers with the engine's guesses.</summary>
    internal async Task LoadLog(string path)
    {
        await this.wizard.LoadAsync(path);
        this.LogName.Text = this.wizard.LogName;
        this.Status.Text = this.wizard.Status;
        this.FindControl<TextBlock>("Summary")!.Text = this.wizard.TableName + " — " + this.wizard.Status;
        this.FillColumnPickers();
        this.FillNumbers();
    }

    /// <summary>The typed numbers in, the proposals out.</summary>
    internal void CalculateCorrections()
    {
        this.PushNumbers();
        this.wizard.Calculate();

        this.Status.Text = this.wizard.Status;
        this.FindControl<TextBlock>("Summary")!.Text = this.wizard.Summary;

        ListBox list = this.FindControl<ListBox>("ResultList")!;
        list.Items.Clear();
        foreach (VeCellResult result in this.wizard.Results)
        {
            list.Items.Add(result);
        }
    }

    /// <summary>The proposals into the open table, as one undoable edit. Returns how many cells changed.</summary>
    internal int ApplyCorrections() => this.wizard.Apply();

    private void OnCalculate(object? sender, RoutedEventArgs e) => this.CalculateCorrections();

    private void OnApply(object? sender, RoutedEventArgs e)
    {
        int changed = this.ApplyCorrections();
        this.Status.Text = changed == 0
            ? "Nothing to apply (no cell had enough samples)."
            : changed + " cell(s) changed in " + this.wizard.TableName + " (one undoable edit — not saved yet).";
    }

    /// <summary>Fill the column pickers; the engine has already guessed from the headings, including the optional rules.</summary>
    private void FillColumnPickers()
    {
        this.Fill(this.FindControl<ComboBox>("RpmBox")!, this.wizard.Headings, this.wizard.RpmIndex);
        this.Fill(this.FindControl<ComboBox>("LoadBox")!, this.wizard.Headings, this.wizard.LoadIndex);
        this.Fill(this.FindControl<ComboBox>("ValueBox")!, this.wizard.Headings, this.wizard.ValueIndex);
        this.Fill(this.FindControl<ComboBox>("TrimBox")!, this.wizard.HeadingsOptional, this.wizard.TrimIndex);
        this.Fill(this.FindControl<ComboBox>("CoolantBox")!, this.wizard.HeadingsOptional, this.wizard.CoolantIndex);
        this.Fill(this.FindControl<ComboBox>("ThrottleBox")!, this.wizard.HeadingsOptional, this.wizard.ThrottleIndex);
        this.Fill(this.FindControl<ComboBox>("InjectorBox")!, this.wizard.HeadingsOptional, this.wizard.InjectorIndex);

        ComboBox mode = this.FindControl<ComboBox>("ModeBox")!;
        if (mode.Items.Count == 0)
        {
            mode.Items.Add("Air/fuel or lambda");
            mode.Items.Add("Fuel trims (long term)");
        }

        mode.SelectedIndex = this.wizard.Mode;
        this.FindControl<CheckBox>("RpmAcross")!.IsChecked = this.wizard.RpmOnColumns;
    }

    private void Fill(ComboBox box, System.Collections.ObjectModel.ObservableCollection<string> choices, int selected)
    {
        box.Items.Clear();
        foreach (string choice in choices)
        {
            box.Items.Add(choice);
        }

        box.SelectedIndex = selected;
    }

    /// <summary>The numbers the engine guessed or defaulted, into the boxes as typed text.</summary>
    private void FillNumbers()
    {
        this.FindControl<TextBox>("TargetBox")!.Text = this.wizard.Target.ToString("0.0", CultureInfo.InvariantCulture);
        this.FindControl<TextBox>("MinSamplesBox")!.Text = this.wizard.MinSamples.ToString(CultureInfo.InvariantCulture);
        this.FindControl<TextBox>("MaxChangeBox")!.Text = this.wizard.MaxChange.ToString("0.#", CultureInfo.InvariantCulture);
        this.FindControl<TextBox>("MinCoolantBox")!.Text = this.wizard.MinCoolant.ToString("0", CultureInfo.InvariantCulture);
        this.FindControl<TextBox>("MaxThrottleRateBox")!.Text = this.wizard.MaxThrottleRate.ToString("0.#", CultureInfo.InvariantCulture);
        this.FindControl<TextBox>("SteadyBox")!.Text = this.wizard.SteadyMs.ToString("0", CultureInfo.InvariantCulture);
        this.FindControl<TextBox>("DelayBox")!.Text = this.wizard.DelayMs.ToString("0", CultureInfo.InvariantCulture);
    }

    /// <summary>The typed numbers back into the engine, invariant culture whatever the screen says.</summary>
    private void PushNumbers()
    {
        this.wizard.Mode = this.FindControl<ComboBox>("ModeBox")!.SelectedIndex;
        this.wizard.RpmIndex = this.FindControl<ComboBox>("RpmBox")!.SelectedIndex;
        this.wizard.LoadIndex = this.FindControl<ComboBox>("LoadBox")!.SelectedIndex;
        this.wizard.ValueIndex = this.FindControl<ComboBox>("ValueBox")!.SelectedIndex;
        this.wizard.TrimIndex = this.FindControl<ComboBox>("TrimBox")!.SelectedIndex;
        this.wizard.CoolantIndex = this.FindControl<ComboBox>("CoolantBox")!.SelectedIndex;
        this.wizard.ThrottleIndex = this.FindControl<ComboBox>("ThrottleBox")!.SelectedIndex;
        this.wizard.InjectorIndex = this.FindControl<ComboBox>("InjectorBox")!.SelectedIndex;
        this.wizard.RpmOnColumns = this.FindControl<CheckBox>("RpmAcross")!.IsChecked == true;
        this.wizard.Target = this.ReadDouble("TargetBox", this.wizard.Target);
        this.wizard.MinSamples = (int)this.ReadDouble("MinSamplesBox", this.wizard.MinSamples);
        this.wizard.MaxChange = this.ReadDouble("MaxChangeBox", this.wizard.MaxChange);
        this.wizard.MinCoolant = this.ReadDouble("MinCoolantBox", this.wizard.MinCoolant);
        this.wizard.MaxThrottleRate = this.ReadDouble("MaxThrottleRateBox", this.wizard.MaxThrottleRate);
        this.wizard.SteadyMs = this.ReadDouble("SteadyBox", this.wizard.SteadyMs);
        this.wizard.DelayMs = this.ReadDouble("DelayBox", this.wizard.DelayMs);
    }

    private double ReadDouble(string boxName, double fallback)
    {
        string? text = this.FindControl<TextBox>(boxName)!.Text?.Trim();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;
    }

    private void OnAnythingChanged(object? sender, SelectionChangedEventArgs e)
    {
        // The mode switching between air/fuel and trims only moves the target box in and out; the numbers are read on Calculate.
    }
}
