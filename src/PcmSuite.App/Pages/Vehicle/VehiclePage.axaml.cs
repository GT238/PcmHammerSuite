using Avalonia.Controls;
using Avalonia.Platform.Storage;
using PcmSuite.App.Services;

namespace PcmSuite.App.Pages.Vehicle;

/// <summary>
/// The Vehicle page's view: everything it decides is in <see cref="VehicleViewModel"/>; this only hands the view model the
/// two things only a view can do - show the picker window, and show the operating system's folder chooser. The hooks are
/// wired lazily, when the person presses a button: at that point the page is in a shown window and its TopLevel is known
/// (wiring at attach time raced the window's own setup and silently wired nothing).
/// </summary>
public partial class VehiclePage : UserControl
{
    public VehiclePage()
    {
        this.InitializeComponent();
    }

    /// <summary>The view model this page shows.</summary>
    public VehicleViewModel ViewModel => (VehicleViewModel)this.DataContext!;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        this.WirePickers();
    }

    /// <summary>
    /// Give the view model the two view-only abilities. Idempotent; safe to call before the page is in a window, because
    /// the window is only looked up when the person actually presses something.
    /// </summary>
    private void WirePickers()
    {
        if (this.DataContext is not VehicleViewModel viewModel)
        {
            return;
        }

        viewModel.PickDevice = async () =>
        {
            Window? window = TopLevel.GetTopLevel(this) as Window;
            if (window == null)
            {
                return null;
            }

            DevicePickerWindow picker = new DevicePickerWindow(viewModel.CreatePickerViewModel());
            await picker.ShowDialog(window);
            return picker.Result;
        };

        viewModel.PickFolder = async () =>
        {
            Window? window = TopLevel.GetTopLevel(this) as Window;
            if (window == null)
            {
                return null;
            }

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
