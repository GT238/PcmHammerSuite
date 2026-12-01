using Avalonia.Controls;
using Avalonia.Interactivity;
using PcmHacking;

namespace PcmSuite.App.Pages.Vehicle;

/// <summary>
/// The interface picker window: shows the picker view model and, on Connect, hands the choice back to whoever showed it
/// (the Vehicle page, which passes it to the ConnectionService). The window opens no interface itself.
/// </summary>
public partial class DevicePickerWindow : Window
{
    public DevicePickerViewModel ViewModel { get; }

    /// <summary>The accepted choice, or null when the window was cancelled.</summary>
    public (DeviceSelection Selection, bool Enable4x)? Result { get; private set; }

    public DevicePickerWindow(DevicePickerViewModel viewModel)
    {
        this.ViewModel = viewModel;
        this.DataContext = viewModel;
        this.InitializeComponent();

        // The lists are filled once the window is up; the searches run off the UI thread and the properties they fill
        // raise their own change notifications.
        _ = this.ViewModel.InitializeAsync();

        this.Accept.Click += this.OnAccept;
        this.Cancel.Click += this.OnCancel;
    }

    private void OnAccept(object? sender, RoutedEventArgs e)
    {
        DeviceSelection? selection = this.ViewModel.BuildSelection();
        if (selection == null)
        {
            // Not a usable choice yet: the status line on the window says what is missing, and it stays open.
            return;
        }

        this.Result = (selection, this.ViewModel.Enable4x);
        this.Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => this.Close();
}
