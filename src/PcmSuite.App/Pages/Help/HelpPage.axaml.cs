using Avalonia.Controls;
using Avalonia.Interactivity;
using PcmSuite.App.Pages.Help;

namespace PcmSuite.App.Pages.Help;

/// <summary>The Help page's view: picking a search result shows the page it came from.</summary>
public partial class HelpPage : UserControl
{
    public HelpPage()
    {
        this.InitializeComponent();
    }

    private void OnResultPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (this.DataContext is HelpViewModel viewModel && this.ResultList.SelectedItem is string result)
        {
            viewModel.ShowTopicOfResult(result);
        }
    }
}
