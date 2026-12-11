using System.Windows.Controls;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class SupportView : UserControl
{
    public SupportView(AppSession session)
    {
        InitializeComponent();
        TitleText.Text = session.T("support.title");
        BodyText.Text = session.T("support.body");

        var phone = session.Settings.Get("support_phone");
        var whatsApp = session.Settings.Get("support_whatsapp");

        ContactLine.Text = string.IsNullOrWhiteSpace(phone)
            ? $"{session.T("support.phone")}: not set - add it in Settings."
            : $"{session.T("support.phone")}: {phone}";

        WhatsAppLine.Text = string.IsNullOrWhiteSpace(whatsApp)
            ? $"{session.T("support.whatsapp")}: not set - add it in Settings."
            : $"{session.T("support.whatsapp")}: {whatsApp}";
    }
}
