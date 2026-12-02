using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using PcmSuite.App.Pages.ReadWrite;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Services;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// Copying tables from a similar BIN: the engine works out where each table of the other BIN's definition sits in the
/// open one (by contents first, inferred ones after), and Apply copies the bytes in — one undoable copy on the
/// Tune page until Save As.
/// </summary>
public partial class FindTablesWindow : Window
{
    private readonly TuneViewModel viewModel;
    private FoundTables? found;

    public FindTablesWindow(TuneViewModel viewModel, IReadOnlyList<(string Path, string Label)> references)
    {
        this.viewModel = viewModel;
        AvaloniaXamlLoader.Load(this);

        ComboBox list = this.FindControl<ComboBox>("ReferenceList")!;
        foreach ((string path, string label) in references)
        {
            list.Items.Add(new ReferenceChoice(path, label));
        }

        if (references.Count > 0)
        {
            list.SelectedIndex = 0;
        }
    }

    private sealed record ReferenceChoice(string Path, string Label)
    {
        public override string ToString() => this.Label;
    }

    private async void OnFind(object? sender, RoutedEventArgs e)
    {
        if (this.FindControl<ComboBox>("ReferenceList")!.SelectedItem is not ReferenceChoice choice)
        {
            return;
        }

        try
        {
            this.found = await this.viewModel.FindTablesAsync(choice.Path, null);
            int byContent = this.found.Result.Count(MatchKind.Content);
            int inferred = this.found.Result.Count(MatchKind.Inferred);
            this.FindControl<TextBox>("Detail")!.Text =
                string.Join("\r\n", this.found.Result.Matches.Select(m => $"{m.Kind}: {m.Source.Name}"));
            this.FindControl<TextBlock>("Summary")!.Text =
                $"{byContent + inferred} tables placed from {System.IO.Path.GetFileName(choice.Path)} ({byContent} by their contents, {inferred} inferred). " +
                "Applying copies their bytes in.";
        }
        catch (Exception exception)
        {
            this.found = null;
            this.FindControl<TextBlock>("Summary")!.Text = "Could not place the tables: " + exception.Message;
            this.FindControl<TextBox>("Detail")!.Text = string.Empty;
        }
    }

    private async void OnApply(object? sender, RoutedEventArgs e)
    {
        if (this.FindControl<ComboBox>("ReferenceList")!.SelectedItem is not ReferenceChoice choice || this.found == null)
        {
            return;
        }

        // Applying adds the placements to the session's definition, then copies those tables' bytes in (one undoable copy).
        this.viewModel.ApplyFound(this.found, this.FindControl<CheckBox>("IncludeInferred")!.IsChecked == true);
        byte[] reference = await File.ReadAllBytesAsync(choice.Path);
        List<TableDefinition> placed = this.found.Result.Placed.Select(m => m.Source).ToList();
        await this.viewModel.CopyTablesFromAsync(reference, placed, System.IO.Path.GetFileName(choice.Path));
        this.Close();
    }

    private void OnClose(object? sender, RoutedEventArgs e) => this.Close();
}
