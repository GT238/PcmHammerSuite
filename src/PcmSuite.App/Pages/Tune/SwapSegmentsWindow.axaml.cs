using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using PcmSuite.App.Pages.ReadWrite;
using PcmSuite.Tune;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// Copying whole calibration segments from a donor BIN into the open one (the engine then re-derives the checksums on
/// save). The engine checks the operating systems agree and warns what the swap does to the GM check before anything
/// changes.
/// </summary>
public partial class SwapSegmentsWindow : Window
{
    private readonly TuneViewModel viewModel;
    private readonly SegmentSwapViewModel swap;

    public SwapSegmentsWindow(TuneViewModel viewModel, IReadOnlyList<(string Path, string Label)> donors)
    {
        this.viewModel = viewModel;
        this.swap = new SegmentSwapViewModel(viewModel.BinName, viewModel.BinData ?? Array.Empty<byte>());
        AvaloniaXamlLoader.Load(this);

        ComboBox list = this.FindControl<ComboBox>("DonorList")!;
        foreach ((string path, string label) in donors)
        {
            list.Items.Add(new DonorChoice(path, label));
        }

        if (donors.Count > 0)
        {
            list.SelectedIndex = 0;
        }

        this.FindControl<TextBlock>("Verdict")!.Text = "The open BIN is " + viewModel.BinName +
            ". Load a donor to see its segments. Nothing changes until the swap is applied, and even then only in memory until Save As.";
    }

    private sealed record DonorChoice(string Path, string Label)
    {
        public override string ToString() => this.Label;
    }

    private async void OnLoadDonor(object? sender, RoutedEventArgs e)
    {
        if (this.FindControl<ComboBox>("DonorList")!.SelectedItem is DonorChoice choice)
        {
            await this.swap.LoadDonorAsync(choice.Path);
            this.FindControl<ListBox>("SegmentList")!.ItemsSource = this.swap.Segments;
            SwapReview? review = this.swap.Review();
            this.FindControl<TextBlock>("Warning")!.Text =
                this.swap.OsVerdict + " " + SegmentSwapGuard.GmCheckNote +
                (review is { Danger: true } ? " " + review.Message : string.Empty);
        }
    }

    private void OnSelectDifferent(object? sender, RoutedEventArgs e) => this.swap.SelectDifferent();

    private void OnSelectNone(object? sender, RoutedEventArgs e) => this.swap.SelectNone();

    private async void OnApply(object? sender, RoutedEventArgs e)
    {
        if (this.swap.Donor == null || this.viewModel.BinData == null)
        {
            return;
        }

        SwapReview? review = this.swap.Review();
        if (review is { Danger: true })
        {
            QuestionWindow question = new QuestionWindow(review.Title, review.Message + "\r\n\r\nSwap anyway?");
            if (!await question.ShowDialog<bool>(this))
            {
                return;
            }
        }

        await this.viewModel.ApplySegmentsAsync(this.swap.Donor, this.swap.Selected, this.swap.DonorName);
        this.Close();
    }

    private void OnClose(object? sender, RoutedEventArgs e) => this.Close();
}
