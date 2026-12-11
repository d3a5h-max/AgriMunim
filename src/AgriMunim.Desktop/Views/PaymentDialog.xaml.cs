using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class PaymentDialog : Window
{
    private readonly AppSession _session;
    private readonly PaymentRepository _payments;
    private readonly long _customerId;
    private readonly string _customerName;
    private readonly ObservableCollection<AllocationRow> _rows = new();
    private readonly Guid _clientToken = Guid.NewGuid();
    private IReadOnlyList<OutstandingInvoice> _outstanding = Array.Empty<OutstandingInvoice>();

    public PaymentDialog(AppSession session, long customerId, string customerName)
    {
        InitializeComponent();
        _session = session;
        _payments = new PaymentRepository(session.Database);
        _customerId = customerId;
        _customerName = customerName;

        TitleText.Text = $"Repayment from {customerName}";
        AllocateButton.Content = "Oldest first";
        CancelButton.Content = "Cancel";
        SaveButton.Content = "Save receipt";
        ModeCombo.SelectedIndex = 0;

        _outstanding = _payments.Outstanding(customerId);
        var total = _outstanding.Sum(invoice => invoice.BalancePaise);
        SummaryText.Text = $"{_outstanding.Count} unpaid bill(s), total ₹{Amount.Format(total)}";

        foreach (var invoice in _outstanding)
        {
            var row = new AllocationRow(invoice);
            row.PropertyChanged += OnAllocationChanged;
            _rows.Add(row);
        }

        AllocationGrid.ItemsSource = _rows;
        AmountBox.Text = Amount.FromPaise(total).ToString("0.00", CultureInfo.InvariantCulture);
        AllocateOldestFirst(total);
    }

    public Payment? Result { get; private set; }

    private long TotalOutstanding => _outstanding.Sum(invoice => invoice.BalancePaise);

    private void OnAmountChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (TryReadAmount(AmountBox.Text, out var amountPaise))
            AllocateOldestFirst(amountPaise);
    }

    private void OnAllocationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!TryReadAmount(AmountBox.Text, out var amountPaise)) return;
        var allocated = _rows.Sum(row => row.AmountPaise);
        MessageText.Text = allocated == amountPaise
            ? string.Empty
            : $"Allocated ₹{Amount.Format(allocated)} of ₹{Amount.Format(amountPaise)}.";
    }

    private void OnAllocate(object sender, RoutedEventArgs e)
    {
        if (TryReadAmount(AmountBox.Text, out var amountPaise))
            AllocateOldestFirst(amountPaise);
    }

    private void AllocateOldestFirst(long amountPaise)
    {
        try
        {
            var allocations = Core.Billing.UdhaarAllocator.OldestFirst(amountPaise, _outstanding);
            var byInvoice = allocations.ToDictionary(row => row.InvoiceId, row => row.AmountPaise);

            foreach (var row in _rows)
                row.SetAmount(byInvoice.TryGetValue(row.InvoiceId, out var paise) ? paise : 0);

            MessageText.Text = string.Empty;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentOutOfRangeException)
        {
            MessageText.Text = ex.Message;
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        if (!TryReadAmount(AmountBox.Text, out var amountPaise) || amountPaise <= 0)
        {
            MessageText.Text = "Enter the amount received in rupees.";
            return;
        }

        var mode = ModeCombo.SelectedIndex switch
        {
            1 => CollectionMode.Upi,
            2 => CollectionMode.BankTransfer,
            3 => CollectionMode.Card,
            _ => CollectionMode.Cash
        };

        var draft = new RepaymentDraft
        {
            CustomerId = _customerId,
            CustomerName = _customerName,
            Date = DateOnly.FromDateTime(DateTime.Today),
            AmountPaise = amountPaise,
            Mode = mode,
            Reference = ReferenceBox.Text,
            Note = NoteBox.Text,
            FinancialYearLabel = string.IsNullOrWhiteSpace(_session.Profile.FinancialYear)
                ? Core.Business.FinancialYear.Containing(DateOnly.FromDateTime(DateTime.Today)).Label
                : _session.Profile.FinancialYear,
            ClientToken = _clientToken,
            Allocations = _rows
                .Select(row => new PaymentAllocation { InvoiceId = row.InvoiceId, AmountPaise = row.AmountPaise })
                .ToList()
        };

        try
        {
            Result = _payments.Save(draft);

            if (PrintReceiptBox.IsChecked == true)
            {
                var allocations = _rows
                    .Where(row => row.AmountPaise > 0)
                    .Select(row => new Core.Billing.ReceiptAllocation(row.Number, Core.Money.Amount.Format(row.AmountPaise)))
                    .ToList();
                var model = Core.Billing.ReceiptPrintModel.FromPayment(
                    Result,
                    _session.Profile,
                    _customerName,
                    allocations,
                    Math.Max(0, TotalOutstanding - Result.AmountPaise),
                    _session.Profile.InvoiceLanguage);
                new ReceiptDialog(_session, model) { Owner = this }.ShowDialog();
            }

            DialogResult = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentOutOfRangeException)
        {
            MessageText.Text = ex.Message;
            _session.Logger.Info("Udhaar payment", ex.Message);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Udhaar payment", ex.ToString());
            MessageText.Text = "The repayment was not saved. Details are in the error log.";
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private static bool TryReadAmount(string text, out long paise)
    {
        paise = 0;
        var trimmed = text.Trim().Replace(",", string.Empty);
        if (trimmed.Length == 0) return false;
        if (!decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var rupees)) return false;
        if (rupees < 0) return false;
        paise = Amount.ToPaise(rupees);
        return true;
    }
}

public sealed class AllocationRow : INotifyPropertyChanged
{
    private string _amountText = "0.00";

    public AllocationRow(OutstandingInvoice invoice)
    {
        InvoiceId = invoice.InvoiceId;
        Number = invoice.Number;
        BalancePaise = invoice.BalancePaise;
        DateText = invoice.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        DueText = invoice.DueDate?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "-";
        BalanceText = Amount.Format(invoice.BalancePaise);
    }

    public long InvoiceId { get; }
    public string Number { get; }
    public long BalancePaise { get; }
    public string DateText { get; }
    public string DueText { get; }
    public string BalanceText { get; }

    public string AmountText
    {
        get => _amountText;
        set
        {
            if (_amountText == value) return;
            _amountText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AmountText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AmountPaise)));
        }
    }

    public long AmountPaise
    {
        get
        {
            var trimmed = _amountText.Trim().Replace(",", string.Empty);
            return decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var rupees)
                ? Amount.ToPaise(rupees)
                : 0;
        }
    }

    public void SetAmount(long paise)
    {
        AmountText = Amount.FromPaise(paise).ToString("0.00", CultureInfo.InvariantCulture);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
