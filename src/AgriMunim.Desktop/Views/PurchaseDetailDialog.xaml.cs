using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class PurchaseDetailDialog : Window
{
    private readonly AppSession _session;
    private readonly PurchaseRepository _purchases;
    private readonly SupplierRepository _suppliers;
    private readonly long _purchaseId;
    private readonly ObservableCollection<PurchaseLineRow> _rows = new();
    private Purchase _purchase;

    public PurchaseDetailDialog(AppSession session, long purchaseId)
    {
        InitializeComponent();
        _session = session;
        _purchases = new PurchaseRepository(session.Database);
        _suppliers = new SupplierRepository(session.Database);
        _purchaseId = purchaseId;
        _purchase = _purchases.Get(purchaseId) ?? throw new InvalidOperationException("The purchase does not exist.");

        SettlementCombo.Items.Add("Credit note");
        SettlementCombo.Items.Add("Cash refund");
        SettlementCombo.SelectedIndex = 0;
        ReturnButton.Content = "Return entered quantities";
        PayButton.Content = "Record payment";
        CloseButton.Content = "Close";
        LineGrid.ItemsSource = _rows;

        Load();
    }

    private void Load()
    {
        _purchase = _purchases.Get(_purchaseId)!;

        TitleText.Text = $"{_purchase.Number} - {_purchase.SupplierName}";
        SummaryText.Text =
            $"Bill {(_purchase.SupplierInvoiceNumber.Length == 0 ? "-" : _purchase.SupplierInvoiceNumber)}  ·  " +
            $"{_purchase.Date:dd MMM yyyy}  ·  Total ₹{Amount.Format(_purchase.GrandTotalPaise)}  ·  " +
            $"Paid ₹{Amount.Format(_purchase.PaidPaise)}  ·  Credited ₹{Amount.Format(_purchase.CreditedPaise)}  ·  " +
            $"Balance ₹{Amount.Format(_purchase.BalancePaise)}";

        _rows.Clear();
        foreach (var line in _purchase.Lines) _rows.Add(new PurchaseLineRow(line));

        PaymentGrid.ItemsSource = _purchases.PaymentHistory(_purchase.SupplierId)
            .Select(payment => new PurchasePaymentRow(payment))
            .ToList();
        ReturnGrid.ItemsSource = _purchases.Returns(_purchaseId)
            .Select(ret => new PurchaseReturnRow(ret))
            .ToList();
    }

    private void OnPay(object sender, RoutedEventArgs e)
    {
        if (_purchase.BalancePaise <= 0)
        {
            MessageText.Text = "Nothing is pending on this purchase.";
            return;
        }

        var dialog = new SupplierPaymentDialog(_session, _purchase.SupplierId, _purchase.SupplierName) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        MessageText.Text = string.Empty;
        Load();
    }

    private void OnReturn(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        var quantities = new Dictionary<long, decimal>();
        foreach (var row in _rows)
        {
            if (!row.TryReturn(out var quantity, out var error))
            {
                MessageText.Text = $"{row.ProductName}: {error}";
                return;
            }

            if (quantity > 0) quantities[row.LineId] = quantity;
        }

        if (quantities.Count == 0)
        {
            MessageText.Text = "Enter the quantity being returned in the Return now column.";
            return;
        }

        var cashRefund = SettlementCombo.SelectedIndex == 1;

        try
        {
            var credit = _purchases.CreateReturn(new PurchaseReturnDraft
            {
                PurchaseId = _purchaseId,
                Date = DateOnly.FromDateTime(DateTime.Today),
                Reason = "Returned to supplier",
                CreditNote = !cashRefund,
                CashRefund = cashRefund,
                FinancialYearLabel = _session.Profile.FinancialYear,
                Quantities = quantities
            });

            MessageText.Text = string.Empty;
            Load();
            var settled = credit.RefundPaise > 0
                ? $"₹{Amount.Format(credit.RefundPaise)} refunded in cash."
                : $"₹{Amount.Format(credit.TotalPaise)} credited.";
            MessageBox.Show($"Return {credit.Number} saved: {settled}", "Return saved");
        }
        catch (InvalidOperationException ex)
        {
            MessageText.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Purchase return", ex.ToString());
            MessageText.Text = "The return was not saved. Details are in the error log.";
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

public sealed class PurchaseLineRow : INotifyPropertyChanged
{
    private string _returnText = string.Empty;

    public PurchaseLineRow(PurchaseLine line)
    {
        LineId = line.Id;
        ProductName = line.ProductName;
        BatchNumber = line.BatchNumber.Length == 0 ? "-" : line.BatchNumber;
        ExpiryText = line.ExpiryDate?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "-";
        ReceivedText = line.QuantityReceived.ToString("0.###", CultureInfo.InvariantCulture);
        ReturnedText = line.QuantityReturned.ToString("0.###", CultureInfo.InvariantCulture);
        RateText = Amount.Format(line.RatePaise);
        AmountText = Amount.Format(line.LineTotalPaise);
        Returnable = line.QuantityReceived - line.QuantityReturned;
    }

    public long LineId { get; }
    public string ProductName { get; }
    public string BatchNumber { get; }
    public string ExpiryText { get; }
    public string ReceivedText { get; }
    public string ReturnedText { get; }
    public string RateText { get; }
    public string AmountText { get; }
    public decimal Returnable { get; }

    public string ReturnText
    {
        get => _returnText;
        set
        {
            if (_returnText == value) return;
            _returnText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ReturnText)));
        }
    }

    public bool TryReturn(out decimal quantity, out string error)
    {
        quantity = 0;
        error = string.Empty;

        var text = ReturnText.Trim();
        if (text.Length == 0) return true;

        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out quantity) || quantity < 0)
        {
            error = "the return quantity is not a number";
            return false;
        }

        if (quantity > Returnable)
        {
            error = $"only {Returnable.ToString("0.###", CultureInfo.InvariantCulture)} can come back";
            return false;
        }

        return true;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class PurchasePaymentRow
{
    public PurchasePaymentRow(SupplierPayment payment)
    {
        ReceiptNumber = payment.ReceiptNumber;
        DateText = payment.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        AmountText = Amount.Format(payment.AmountPaise);
        ModeText = payment.Mode switch
        {
            CollectionMode.Upi => "UPI",
            CollectionMode.BankTransfer => "Bank",
            CollectionMode.Card => "Card",
            _ => "Cash"
        };
        Reference = payment.Reference.Length == 0 ? "-" : payment.Reference;
    }

    public string ReceiptNumber { get; }
    public string DateText { get; }
    public string AmountText { get; }
    public string ModeText { get; }
    public string Reference { get; }
}

public sealed class PurchaseReturnRow
{
    public PurchaseReturnRow(PurchaseReturn credit)
    {
        Number = credit.Number;
        DateText = credit.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        AmountText = Amount.Format(credit.TotalPaise);
        CreditText = credit.CreditNote ? "Yes" : "No";
        RefundText = credit.RefundPaise > 0 ? Amount.Format(credit.RefundPaise) : "-";
        Reason = credit.Reason.Length == 0 ? "-" : credit.Reason;
    }

    public string Number { get; }
    public string DateText { get; }
    public string AmountText { get; }
    public string CreditText { get; }
    public string RefundText { get; }
    public string Reason { get; }
}
