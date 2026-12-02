using Avalonia.Controls;
using PcmSuite.App.Pages.ReadWrite;

namespace PcmSuite.App.Pages.TroubleCodes;

/// <summary>
/// The Trouble codes page's view. The decisions are in <see cref="TroubleCodesViewModel"/>; the view supplies the yes/no
/// dialog, which only a window can show.
/// </summary>
public partial class TroubleCodesPage : UserControl
{
    public TroubleCodesPage()
    {
        this.InitializeComponent();
        this.DataContextChanged += (_, _) => this.WireDialog();
    }

    private void WireDialog()
    {
        if (this.DataContext is not TroubleCodesViewModel viewModel)
        {
            return;
        }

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
    }
}
