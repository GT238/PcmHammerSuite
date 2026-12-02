using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// The compare workbench: every table that differs from the comparison BIN, so the person can walk their edits one by
/// one. Double click (or Show) puts the table in the page's editor.
/// </summary>
public partial class CompareWorkbenchWindow : Window
{
    private readonly TuneViewModel viewModel;

    public CompareWorkbenchWindow(TuneViewModel viewModel)
    {
        this.viewModel = viewModel;
        AvaloniaXamlLoader.Load(this);
        this.Refresh();
    }

    /// <summary>The tree's table nodes, flattened: those marked changed while comparing.</summary>
    private List<ParameterNode> ChangedTables()
    {
        List<ParameterNode> changed = new();
        this.Walk(this.viewModel.Categories, changed);
        return changed;
    }

    private void Walk(System.Collections.ObjectModel.ObservableCollection<ParameterNode> nodes, List<ParameterNode> changed)
    {
        foreach (ParameterNode node in nodes)
        {
            if (node.Table != null && node.HasChanges)
            {
                changed.Add(node);
            }

            this.Walk(node.Children, changed);
        }
    }

    private void Refresh()
    {
        ListBox list = this.FindControl<ListBox>("TableList")!;
        this.FindControl<TextBlock>("Heading")!.Text = this.viewModel.IsComparing
            ? "These tables differ from " + this.viewModel.ReferenceName + ". Double click one to open it."
            : "Open a comparison first (Compare with BIN… or the stock BIN).";

        list.Items.Clear();
        foreach (ParameterNode node in this.ChangedTables())
        {
            ListBoxItem item = new() { Content = node.Name, Tag = node };
            item.DoubleTapped += (_, _) => this.ShowTable(item);
            list.Items.Add(item);
        }

        if (list.Items.Count == 0 && this.viewModel.IsComparing)
        {
            list.Items.Add(new ListBoxItem { Content = "(no table differs)", IsEnabled = false });
        }
    }

    private void ShowTable(ListBoxItem item)
    {
        if (item.Tag is ParameterNode node)
        {
            this.viewModel.SelectedNode = node;
            this.Close();
        }
    }

    private void OnShow(object? sender, RoutedEventArgs e)
    {
        if (this.FindControl<ListBox>("TableList")!.SelectedItem is ListBoxItem item)
        {
            this.ShowTable(item);
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => this.Close();
}
