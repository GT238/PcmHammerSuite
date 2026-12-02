using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PcmSuite.App.Pages.Help;

namespace PcmSuite.App.Pages.Help;

/// <summary>
/// The Help page's view. The manuals are HTML: they load into the built-in web view, and the "Open in your browser"
/// button beside them is the way out wherever the built-in view does not work. The app's own pages are plain text.
/// </summary>
public partial class HelpPage : UserControl
{
    private NativeWebView? web;

    public HelpPage()
    {
        this.InitializeComponent();
        this.DataContextChanged += (_, _) =>
        {
            if (this.watched != null)
            {
                this.watched.PropertyChanged -= this.OnViewModelChanged;
            }

            this.watched = this.ViewModel;
            if (this.watched != null)
            {
                this.watched.PropertyChanged += this.OnViewModelChanged;
            }

            this.ShowTopic();
        };
    }

    private HelpViewModel? watched;

    /// <summary>A different topic was picked (from the list or from a search result): load it. Without this the web view
    /// was only ever filled when the page first got its data, so choosing a manual afterwards showed an empty pane.</summary>
    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HelpViewModel.PageHtml) or nameof(HelpViewModel.SelectedTopic))
        {
            this.ShowTopic();
        }
    }

    private HelpViewModel? ViewModel => this.DataContext as HelpViewModel;

    /// <summary>Show the selected topic: a manual into the web view, an app page as text.</summary>
    private void ShowTopic()
    {
        HelpViewModel? viewModel = this.ViewModel;
        if (viewModel == null)
        {
            return;
        }

        if (viewModel.PageHtml != null)
        {
            try
            {
                if (this.web == null)
                {
                    this.web = new NativeWebView();
                    this.FindControl<ContentControl>("WebViewHost")!.Content = this.web;
                }

                // The page goes through a temporary file: some web views will not draw a data: address.
                string folder = Path.Combine(Path.GetTempPath(), "PcmSuite-pages");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, viewModel.SelectedTopic + ".html");
                // The web view draws no page colour of its own, so the manual's dark text landed on the app's dark window:
                // give the page a white background (the copy opened in the browser already has one).
                File.WriteAllText(path, "<style>html{background:#ffffff;color:#1a1a1a}</style>" + viewModel.PageHtml);
                this.web.Source = new Uri(path);
            }
            catch (Exception)
            {
                // No web view at all: hide it; the browser button beside the manual still opens the page.
                this.FindControl<ContentControl>("WebViewHost")!.IsVisible = false;
            }
        }

        // The host's visibility follows PageHtml in the XAML: setting it here would replace that binding, and the pane
        // would stay hidden after the first app page was shown.
    }

    private async void OnOpenInBrowser(object? sender, RoutedEventArgs e)
    {
        HelpViewModel? viewModel = this.ViewModel;
        if (viewModel?.PageHtml == null)
        {
            return;
        }

        try
        {
            string folder = Path.Combine(Path.GetTempPath(), "PcmSuite-pages");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, (viewModel.SelectedTopic ?? "manual") + "-to-open.html");
            File.WriteAllText(path, viewModel.PageHtml);

            if (TopLevel.GetTopLevel(this) is { } top)
            {
                await top.Launcher.LaunchFileInfoAsync(new FileInfo(path));
            }
        }
        catch (Exception)
        {
            // Nothing more to do: the notice on the page already offers the browser button.
        }
    }

    private void OnResultPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (this.ViewModel is { } viewModel && this.ResultList.SelectedItem is string result)
        {
            viewModel.ShowTopicOfResult(result);
        }
    }
}
