using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PcmSuite.App.Pages.ReadWrite;

/// <summary>
/// A yes/no question for the operations that need one answered - the managers' confirmations and this page's own
/// before a write or a cancel. Shown modally; Yes closes with true, No with false.
/// </summary>
public partial class QuestionWindow : Window
{
    /// <param name="informationOnly">Just tells the person something: one OK button, no question.</param>
    public QuestionWindow(string title, string message, bool informationOnly = false)
    {
        this.InitializeComponent();
        this.Title = title;
        this.MessageText.Text = message;
        if (informationOnly)
        {
            this.YesButton.IsVisible = false;
            this.NoButton.Content = "OK";
        }
    }

    private void OnYes(object? sender, RoutedEventArgs e) => this.Close(true);

    private void OnNo(object? sender, RoutedEventArgs e) => this.Close(false);
}
