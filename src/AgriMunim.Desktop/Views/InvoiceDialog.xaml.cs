using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Billing;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Localization;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class InvoiceDialog : Window
{
    private readonly AppSession _session;
    private readonly BillingRepository _billing;
    private readonly CustomerRepository _customers;
    private readonly long _invoiceId;
    private Invoice _invoice;
    private AppLanguage _language;
    private InvoicePaper _paper;
    private string? _pdfPath;
    private bool _loaded;

    public InvoiceDialog(AppSession session, long invoiceId)
    {
        InitializeComponent();
        _session = session;
        _billing = new BillingRepository(session.Database);
        _customers = new CustomerRepository(session.Database);
        _invoiceId = invoiceId;
        _invoice = _billing.Get(invoiceId) ?? throw new InvalidOperationException("The invoice does not exist.");
        _language = session.Profile.InvoiceLanguage;
        _paper = InvoicePapers.Parse(session.Profile.PaperSize);

        FillCombos();
        LocaliseChrome();
        _loaded = true;
        Render();
    }

    /// <summary>Saved automatically by the billing screen; reused by Open PDF.</summary>
    public string? LastPdfPath => _pdfPath;

    private void FillCombos()
    {
        foreach (var language in new[] { AppLanguage.English, AppLanguage.Marathi, AppLanguage.Hindi })
            LanguageCombo.Items.Add(new ComboBoxItem { Content = LanguageName(language), Tag = language });
        LanguageCombo.SelectedIndex = Array.IndexOf(new[] { AppLanguage.English, AppLanguage.Marathi, AppLanguage.Hindi }, _language);

        foreach (var paper in new[] { InvoicePaper.A4, InvoicePaper.A5, InvoicePaper.Thermal80, InvoicePaper.Thermal58 })
            PaperCombo.Items.Add(new ComboBoxItem { Content = InvoicePapers.Label(paper), Tag = paper });
        PaperCombo.SelectedIndex = Array.IndexOf(
            new[] { InvoicePaper.A4, InvoicePaper.A5, InvoicePaper.Thermal80, InvoicePaper.Thermal58 }, _paper);
    }

    private void LocaliseChrome()
    {
        var t = (string key) => AppStrings.T(_language, key);
        LanguageLabel.Text = t("invoice.language");
        PaperLabel.Text = t("invoice.paper");
        PrintButton.Content = t("invoice.print");
        SavePdfButton.Content = t("invoice.savePdf");
        OpenPdfButton.Content = t("invoice.openPdf");
        ReturnButton.Content = "Return goods";
        TaxableLabel.Text = t("invoice.taxable");
        CgstLabel.Text = t("invoice.cgst");
        SgstLabel.Text = t("invoice.sgst");
        IgstLabel.Text = t("invoice.igst");
        RoundOffLabel.Text = t("invoice.roundOff");
        TotalLabel.Text = t("invoice.total");
        PaidLabel.Text = t("invoice.paid");
    }

    private Customer? InvoiceCustomer =>
        _invoice.CustomerId is { } id ? _customers.Get(id) : null;

    private InvoicePrintModel BuildModel() =>
        InvoicePrintModel.From(_invoice, _session.Profile, InvoiceCustomer, _language, _paper);

    private void Render()
    {
        var model = BuildModel();
        Preview.Document = InvoiceDocumentBuilder.Build(model);

        NumberText.Text = _invoice.Number;
        MetaText.Text = $"{_invoice.InvoiceDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)} - " +
                        $"{model.CustomerName} - {model.Meta[2].Value}";
        StatusText.Text = _invoice.Status == InvoiceStatus.Cancelled
            ? $"{AppStrings.T(_language, "invoice.cancelled")}: {_invoice.CancelReason}"
            : "Active";
        StatusText.Foreground = _invoice.Status == InvoiceStatus.Cancelled
            ? (System.Windows.Media.Brush)FindResource("Danger")
            : (System.Windows.Media.Brush)FindResource("Brand");

        LinesGrid.ItemsSource = _invoice.Lines.Select(line => new
        {
            line.Description,
            QuantityText = $"{line.Quantity.ToString("0.###", CultureInfo.InvariantCulture)} {Core.Business.Units.Label(line.Unit)}",
            TotalText = Amount.Format(line.LineTotalPaise)
        }).ToList();

        CancelPanel.Visibility = _invoice.Status == InvoiceStatus.Active ? Visibility.Visible : Visibility.Collapsed;
        ReturnButton.Visibility = _invoice.Status == InvoiceStatus.Active ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnViewOptionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        if (LanguageCombo.SelectedItem is ComboBoxItem language) _language = (AppLanguage)language.Tag;
        if (PaperCombo.SelectedItem is ComboBoxItem paper) _paper = (InvoicePaper)paper.Tag;
        LocaliseChrome();
        Render();
    }

    private void OnPrint(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;
        try
        {
            InvoicePrinter.Print(BuildModel());
        }
        catch (Exception ex)
        {
            _session.Logger.Error("BillingPrint", ex.ToString());
            MessageText.Text = AppStrings.T(_language, "invoice.printFailed");
        }
    }

    private void OnSavePdf(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;
        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = AppStrings.T(_language, "invoice.savePdf"),
                Filter = "PDF (*.pdf)|*.pdf",
                FileName = InvoiceDocumentBuilder.SuggestedFileName(BuildModel()),
                InitialDirectory = InvoiceFiles.Folder(_session),
                OverwritePrompt = true
            };
            Directory.CreateDirectory(InvoiceFiles.Folder(_session));

            if (dialog.ShowDialog(this) != true) return;
            InvoicePrinter.SavePdf(BuildModel(), dialog.FileName);
            _pdfPath = dialog.FileName;
            MessageText.Text = $"{AppStrings.T(_language, "invoice.saved")} {dialog.FileName}";
        }
        catch (Exception ex)
        {
            _session.Logger.Error("BillingPdf", ex.ToString());
            MessageText.Text = AppStrings.T(_language, "invoice.saveFailed");
        }
    }

    private void OnOpenPdf(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;
        var path = _pdfPath ?? InvoiceFiles.DefaultPath(_session, _invoice);
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                InvoicePrinter.SavePdf(BuildModel(), path);
                _pdfPath = path;
            }

            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _session.Logger.Error("BillingPdf", ex.ToString());
            MessageText.Text = AppStrings.T(_language, "invoice.saveFailed");
        }
    }

    private void OnReturn(object sender, RoutedEventArgs e)
    {
        var dialog = new SaleReturnDialog(_session, _invoiceId) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _invoice = _billing.Get(_invoiceId)!;
            Render();
            MessageText.Text = $"Credit note recorded. Bill balance is now {Amount.Format(_invoice.BalancePaise)}.";
        }
    }

    private void OnCancelBill(object sender, RoutedEventArgs e)
    {
        var reason = ReasonBox.Text.Trim();
        if (reason.Length == 0)
        {
            MessageText.Text = "Write why the bill is being cancelled. It is saved with the bill.";
            return;
        }

        var confirm = MessageBox.Show(
            $"Cancel bill {_invoice.Number} and return its stock?",
            "Cancel bill",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            _billing.Cancel(_invoiceId, reason);
            _invoice = _billing.Get(_invoiceId)!;
            Render();
            MessageText.Text = "Bill cancelled and stock returned.";
            _session.Logger.Info("Billing", $"Cancelled {_invoice.Number}: {reason}");
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Billing", ex.ToString());
            MessageText.Text = "The bill was not cancelled. Details are in the error log.";
        }
    }

    private static string LanguageName(AppLanguage language) => language switch
    {
        AppLanguage.Marathi => "मराठी",
        AppLanguage.Hindi => "हिन्दी",
        _ => "English"
    };
}
