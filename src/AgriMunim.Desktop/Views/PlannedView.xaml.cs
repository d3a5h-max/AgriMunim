using System.Windows.Controls;

namespace AgriMunim.Desktop.Views;

/// <summary>A screen that a later phase of the roadmap will build, said plainly.</summary>
public partial class PlannedView : UserControl
{
    public PlannedView(string title, string body)
    {
        InitializeComponent();
        TitleText.Text = title;
        BodyText.Text = body;
    }
}
