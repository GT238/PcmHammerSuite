using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PcmSuite.App.Pages.Settings;

namespace PcmSuite.App.Pages.Settings;

/// <summary>
/// The Settings page's view: the folder chooser needs a TopLevel, and the look choice needs the application object.
/// </summary>
public partial class SettingsPage : UserControl
{
    private bool wired;

    public SettingsPage()
    {
        this.InitializeComponent();
        this.DataContextChanged += (_, _) => this.Wire();
    }

    private void Wire()
    {
        if (this.DataContext is not SettingsViewModel viewModel || this.wired)
        {
            return;
        }

        this.wired = true;
        viewModel.PickFolder = async () =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top)
            {
                return null;
            }

            FolderPickerOpenOptions options = new()
            {
                Title = "Choose the folder the projects are kept in",
                AllowMultiple = false,
            };

            IReadOnlyList<IStorageFolder> folders = await top.StorageProvider.OpenFolderPickerAsync(options);
            return folders.Count > 0 ? folders[0].Path.LocalPath : null;
        };

        viewModel.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(SettingsViewModel.ThemeText) && Application.Current != null)
            {
                Application.Current.RequestedThemeVariant = viewModel.ThemeText switch
                {
                    "Light" => ThemeVariant.Light,
                    "Dark" => ThemeVariant.Dark,
                    _ => ThemeVariant.Default,
                };
            }
        };
    }
}
