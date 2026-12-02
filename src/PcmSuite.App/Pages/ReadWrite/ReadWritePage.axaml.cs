using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PcmSuite.App.Services;

namespace PcmSuite.App.Pages.ReadWrite;

/// <summary>
/// The Read and write page's view: the decisions live in <see cref="ReadWriteViewModel"/>; this only supplies the things
/// a view can do - marshal to the UI thread, show the yes/no dialog, and show a save dialog if a read cannot be written
/// where it was asked to. The hooks look the window up when they are actually called, so they work whenever the page is
/// on screen and need no setup races.
/// </summary>
public partial class ReadWritePage : UserControl
{
    public ReadWritePage()
    {
        this.InitializeComponent();
        this.DataContextChanged += (_, _) => this.WireHooks();
    }

    /// <summary>The view model this page shows.</summary>
    public ReadWriteViewModel ViewModel => (ReadWriteViewModel)this.DataContext!;

    private void WireHooks()
    {
        if (this.DataContext is not ReadWriteViewModel viewModel)
        {
            return;
        }

        // Keep the operation log showing the newest line while an operation streams by.
        viewModel.OperationLog.CollectionChanged += (_, _) =>
        {
            if (this.OperationLogList.Items.Count > 0)
            {
                this.OperationLogList.ScrollIntoView(this.OperationLogList.Items[^1]);
            }
        };

        // Progress arrives from the engines' working threads; the properties must change on the UI thread.
        viewModel.UiInvoke = action => Dispatcher.UIThread.InvokeAsync(action).GetTask();

        viewModel.PromptYesNo = async (title, message) =>
        {
            Window? window = TopLevel.GetTopLevel(this) as Window;
            if (window == null)
            {
                return false;
            }

            QuestionWindow question = new QuestionWindow(title, message);
            return await question.ShowDialog<bool>(window);
        };

        // Browse: any BIN or PHZ from anywhere (an operating system for an OS change is rarely in the project).
        viewModel.PickBinFile = async startFolder =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top)
            {
                return null;
            }

            IStorageFolder? start = startFolder != null && Directory.Exists(startFolder)
                ? await top.StorageProvider.TryGetFolderFromPathAsync(startFolder)
                : null;
            var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose the file to verify or write",
                AllowMultiple = false,
                SuggestedStartLocation = start,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("PCM images") { Patterns = new[] { "*.bin", "*.phz" } },
                    FilePickerFileTypes.All,
                },
            });

            return picked.Count == 1 ? picked[0].TryGetLocalPath() : null;
        };

        viewModel.PickSavePath = async () =>
        {
            Window? window = TopLevel.GetTopLevel(this) as Window;
            if (window == null)
            {
                return null;
            }

            var options = new FilePickerSaveOptions
            {
                Title = "Save the read as",
                SuggestedFileName = "PCM_Read.bin",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("PCM image") { Patterns = new[] { "*.bin" } },
                },
            };

            var file = await window.StorageProvider.SaveFilePickerAsync(options);
            return file?.Path.LocalPath;
        };
    }
}
