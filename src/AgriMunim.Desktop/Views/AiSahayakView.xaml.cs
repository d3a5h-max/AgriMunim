using System.Windows.Controls;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

/// <summary>AI Sahayak is documented as a later phase, so version 1 says so and nothing more.</summary>
public partial class AiSahayakView : UserControl
{
    public AiSahayakView(AppSession session)
    {
        InitializeComponent();
        TitleText.Text = session.T("ai.title");
        BodyText.Text = session.T("ai.body");
        NoteText.Text = "The AI Sahayak from the future-phase document is not part of this version. No AI feature is running here.";
    }
}
