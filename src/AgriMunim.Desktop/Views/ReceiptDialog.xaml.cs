using System.Windows;
using AgriMunim.Core.Billing;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Localization;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class ReceiptDialog : Window
{
    private readonly AppSession _session;
    private readonly ReceiptPrintModel _model;
    private readonly AppLanguage _language;

    public ReceiptDialog(AppSession session, ReceiptPrintModel model)
    {
        InitializeComponent();
        _session = session;
        _model = model;
        _language = session.Profile.InvoiceLanguage;

        Preview.Document = ReceiptDocumentBuilder.Build(model);
        PrintButton.Content = AppStrings.T(_language, "invoice.print");
        SavePdfButton.Content = AppStrings.T(_language, "invoice.savePdf");
        CloseButton.Content = "Close";
    }

    private void OnPrint(object sender, RoutedEventArgs e)
    {
        try
        {
            DocumentPages.Print(ReceiptDocumentBuilder.Build(_model), _model.Fields[0].Value);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("ReceiptPrint", ex.ToString());
            MessageBox.Show(this, AppStrings.T(_language, "invoice.printFailed"), "Receipt",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnSavePdf(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = AppStrings.T(_language, "invoice.savePdf"),
                Filter = "PDF (*.pdf)|*.pdf",
                FileName = _model.Fields[0].Value.Replace('/', '-') + ".pdf",
                InitialDirectory = InvoiceFiles.Folder(_session),
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) != true) return;
            DocumentPages.SavePdf(ReceiptDocumentBuilder.Build(_model), _model.Paper, dialog.FileName);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("ReceiptPdf", ex.ToString());
            MessageBox.Show(this, AppStrings.T(_language, "invoice.saveFailed"), "Receipt",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
