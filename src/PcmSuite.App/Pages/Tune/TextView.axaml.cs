using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace PcmSuite.App.Pages.Tune;

/// <summary>A small window that shows text: the change log, an export result, a report.</summary>
public partial class TextWindow : Window
{
    public TextWindow(string title, string text)
    {
        AvaloniaXamlLoader.Load(this);
        this.Title = title;
        this.Width = 760;
        this.Height = 520;
        this.FindControl<TextBox>("Text")!.Text = text;
    }
}
