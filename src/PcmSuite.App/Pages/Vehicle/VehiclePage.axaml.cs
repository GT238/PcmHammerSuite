using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using PcmSuite.App.Services;

namespace PcmSuite.App.Pages.Vehicle;

/// <summary>
/// The Vehicle page's view: everything it decides is in <see cref="VehicleViewModel"/>; this only hands the view model the
/// two things only a view can do - show the picker window, and show the operating system's folder chooser.
/// </summary>
public partial class VehiclePage : UserControl
{
    private bool pickersWired;

    public VehiclePage()
    {
        this.InitializeComponent();
        this.AttachedToLogicalTree += (_, _) => this.WirePickers();
    }

    /// <summary>The view model this page shows.</summary>
    public VehicleViewModel ViewModel => (VehicleViewModel)this.DataContext!;

    private void WirePickers()
    {
        if (this.pickersWired || this.DataContext is not VehicleViewModel viewModel)
        {
            return;
        }

        Window? window = TopLevel.GetTopLevel(this) as Window;
        if (window == null)
        {
            return;
        }

        this.pickersWired = true;

        viewModel.PickDevice = async () =>
        {
            DevicePickerWindow picker = new DevicePickerWindow(viewModel.CreatePickerViewModel());
            await picker.ShowDialog(window);
            return picker.Result;
        };

        viewModel.PickFolder = async () =>
        {
            FolderPickerOpenOptions options = new FolderPickerOpenOptions
            {
                Title = "Choose the folder the projects are kept in",
                AllowMultiple = false,
            };

            IReadOnlyList<IStorageFolder> folders = await window.StorageProvider.OpenFolderPickerAsync(options);
            return folders.Count > 0 ? folders[0].Path.LocalPath : null;
        };
    }
}
