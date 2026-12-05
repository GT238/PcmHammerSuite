using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using PcmSuite.Tune;

namespace PcmSuite.App.Pages.Tune;

/// <summary>
/// Saving calibration segments out of the open P01/P59 BIN as fragment files with a sidecar, or putting one back in
/// memory (the engine then rebuilds the checksums on Save As). The engine's own screen is the standalone Tuner's; this
/// is the suite's view of the same view model.
/// </summary>
public partial class SegmentFilesWindow : Window
{
    private readonly TuneViewModel tune;
    private readonly SegmentExportViewModel model;

    public SegmentFilesWindow(TuneViewModel tune)
    {
        this.tune = tune;
        this.model = new SegmentExportViewModel(tune.BinName, tune.BinData ?? Array.Empty<byte>());
        AvaloniaXamlLoader.Load(this);
        this.DataContext = this.model;
        this.FindControl<TextBlock>("Heading")!.Text =
            "Save and put back calibration segments - open BIN: " + tune.BinName;
    }

    private void OnSelectAll(object? sender, RoutedEventArgs e) => this.model.SelectAll();

    private void OnSelectNone(object? sender, RoutedEventArgs e) => this.model.SelectNone();

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFolder> folders = await this.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Save the segment files in",
            AllowMultiple = false,
            SuggestedStartLocation = await this.StartFolderAsync(),
        });

        string? path = folders.Count == 1 ? folders[0].TryGetLocalPath() : null;
        if (path != null)
        {
            await this.model.SaveAsync(path);
        }
    }

    private async void OnPutBack(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> files = await this.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a saved segment",
            AllowMultiple = false,
            SuggestedStartLocation = await this.StartFolderAsync(),
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Saved segments") { Patterns = new[] { "*.segment.bin" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });

        string? path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (path == null)
        {
            return;
        }

        if (await this.tune.PlaceFragmentAsync(path))
        {
            this.Close();
            return;
        }

        this.model.Status = this.tune.Status;
    }

    private async Task<IStorageFolder?> StartFolderAsync()
    {
        if (this.tune.BinPath is not { } bin || Path.GetDirectoryName(bin) is not { } folder)
        {
            return null;
        }

        return await this.StorageProvider.TryGetFolderFromPathAsync(folder);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => this.Close();
}
