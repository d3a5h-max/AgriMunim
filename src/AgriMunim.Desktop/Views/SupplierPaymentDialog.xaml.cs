using System.Globalization;
using System.Windows;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class SupplierPaymentDialog : Window
{
    private readonly AppSession _session;
    private readonly PurchaseRepository _purchases;
    private readonly long _supplierId;
    private readonly string _supplierName;
    private readonly Guid _clientToken = Guid.NewGuid();
    private readonly IReadOnlyList<OutstandingPurchase> _outstanding;

    public SupplierPaymentDialog(AppSession session, long supplierId, string supplierName)
    {
        InitializeComponent();
        _session = session;
        _purchases = new PurchaseRepository(session.Database);
        _supplierId = supplierId;
        _supplierName = supplierName;

        TitleText.Text = $"Payment to {supplierName}";
        CancelButton.Content = "Cancel";
        SaveButton.Content = "Save payment";

        _outstanding = _purchases.Outstanding(supplierId);
        var total = _outstanding.Sum(row => row.BalancePaise);
        SummaryText.Text = $"{_outstanding.Count} bill(s) pending, total ₹{Amount.Format(total)}";

        OutstandingGrid.ItemsSource = _outstanding.Select(row => new SupplierOutstandingRow(row)).ToList();
        AmountBox.Text = Amount.FromPaise(total).ToString("0.00", CultureInfo.InvariantCulture);
    }

    public SupplierPayment? Result { get; private set; }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        var text = AmountBox.Text.Trim().Replace(",", string.Empty);
        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var rupees) || rupees <= 0)
        {
            MessageText.Text = "Enter the amount paid in rupees.";
            return;
        }

        var mode = ModeCombo.SelectedIndex switch
        {
            1 => CollectionMode.Upi,
            2 => CollectionMode.BankTransfer,
            3 => CollectionMode.Card,
            _ => CollectionMode.Cash
        };

        try
        {
            Result = _purchases.Pay(new SupplierPaymentDraft
            {
                SupplierId = _supplierId,
                SupplierName = _supplierName,
                Date = DateOnly.FromDateTime(DateTime.Today),
                AmountPaise = Amount.ToPaise(rupees),
                Mode = mode,
                Reference = ReferenceBox.Text,
                Note = NoteBox.Text,
                FinancialYearLabel = _session.Profile.FinancialYear,
                ClientToken = _clientToken
            });
            if (PrintReceiptBox.IsChecked == true)
            {
                var allocations = Result.Allocations
                    .Select(row => new Core.Billing.ReceiptAllocation(row.PurchaseNumber, Core.Money.Amount.Format(row.AmountPaise)))
                    .ToList();
                var payable = Math.Max(0, _outstanding.Sum(row => row.BalancePaise) - Result.AmountPaise);
                var model = Core.Billing.ReceiptPrintModel.FromSupplierPayment(
                    Result,
                    _session.Profile,
                    allocations,
                    payable,
                    _session.Profile.InvoiceLanguage);
                new ReceiptDialog(_session, model) { Owner = this }.ShowDialog();
            }

            DialogResult = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentOutOfRangeException)
        {
            MessageText.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Supplier payment", ex.ToString());
            MessageText.Text = "The payment was not saved. Details are in the error log.";
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}

public sealed class SupplierOutstandingRow
{
    public SupplierOutstandingRow(OutstandingPurchase purchase)
    {
        Number = purchase.Number;
        DateText = purchase.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        DueText = purchase.DueDate?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "-";
        BalanceText = Amount.Format(purchase.BalancePaise);
    }

    public string Number { get; }
    public string DateText { get; }
    public string DueText { get; }
    public string BalanceText { get; }
}
