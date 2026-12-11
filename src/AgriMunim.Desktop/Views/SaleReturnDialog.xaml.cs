using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class SaleReturnDialog : Window
{
    private sealed class ReturnRow : INotifyPropertyChanged
    {
        private string _returnText = string.Empty;

        public required InvoiceLine Line { get; init; }
        public required decimal AlreadyReturned { get; init; }

        public string Description => Line.Description;
        public string Batch => string.IsNullOrWhiteSpace(Line.BatchNumber) ? "—" : Line.BatchNumber;
        public string SoldText => Line.Quantity.ToString("0.###", CultureInfo.InvariantCulture);
        public string ReturnedText => AlreadyReturned.ToString("0.###", CultureInfo.InvariantCulture);
        public decimal Remaining => Line.Quantity - AlreadyReturned;

        public string ReturnText
        {
            get => _returnText;
            set
            {
                _returnText = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ReturnText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CreditText)));
            }
        }

        public bool TryGetQuantity(out decimal quantity, out string error)
        {
            quantity = 0;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(_returnText)) return false;
            if (!decimal.TryParse(_returnText, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                || parsed <= 0)
            {
                error = "Enter a quantity more than zero.";
                return false;
            }
            if (parsed > Remaining)
            {
                error = $"Only {Remaining:0.###} can come back on this line.";
                return false;
            }
            quantity = parsed;
            return true;
        }

        public long CreditPaise =>
            TryGetQuantity(out var quantity, out _)
                ? (long)Math.Round((Line.TaxablePaise + Line.TaxPaise) * quantity / Line.Quantity, MidpointRounding.AwayFromZero)
                : 0;

        public string CreditText => Amount.Format(CreditPaise);

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private readonly AppSession _session;
    private readonly SaleReturnRepository _returns;
    private readonly long _invoiceId;
    private Invoice _invoice;
    private bool _loaded;

    public SaleReturnDialog(AppSession session, long invoiceId)
    {
        InitializeComponent();
        _session = session;
        _returns = new SaleReturnRepository(session.Database);
        _invoiceId = invoiceId;
        _invoice = new BillingRepository(session.Database).Get(invoiceId)
            ?? throw new InvalidOperationException("The invoice does not exist.");

        TitleText.Text = "Return goods";
        BillText.Text = $"{_invoice.Number} - {_invoice.CustomerName} - {Amount.Format(_invoice.GrandTotalPaise)}";
        ConditionCombo.SelectedIndex = 0;
        SettlementCombo.SelectedIndex = 0;
        _loaded = true;
        Reload();
    }

    private void Reload()
    {
        _invoice = new BillingRepository(_session.Database).Get(_invoiceId)!;
        var returned = _returns.ReturnedByLine(_invoiceId);
        LinesGrid.ItemsSource = new ObservableCollection<ReturnRow>(
            _invoice.Lines.Select(line => new ReturnRow
            {
                Line = line,
                AlreadyReturned = returned.TryGetValue(line.Id, out var quantity) ? quantity : 0m
            }));
        Recalculate();
    }

    private void Recalculate()
    {
        var total = 0L;
        if (LinesGrid.ItemsSource is IEnumerable<ReturnRow> rows)
        {
            foreach (var row in rows) total += row.CreditPaise;
        }

        TotalText.Text = Amount.Format(total);
    }

    private void OnConditionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded) return;
        Recalculate();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;
        var rows = (LinesGrid.ItemsSource as IEnumerable<ReturnRow> ?? Enumerable.Empty<ReturnRow>())
            .Select(row => (Row: row, Quantity: row.TryGetQuantity(out var q, out var err) ? q : -1, Error: err))
            .ToList();

        var bad = rows.FirstOrDefault(pair => pair.Error.Length > 0);
        if (bad.Row is not null)
        {
            MessageText.Text = $"{bad.Row.Description}: {bad.Error}";
            return;
        }

        var quantities = rows.Where(pair => pair.Quantity > 0)
            .Select(pair => (pair.Row.Line.Id, pair.Quantity))
            .ToList();
        if (quantities.Count == 0)
        {
            MessageText.Text = "Enter the quantity being returned on at least one line.";
            return;
        }

        if (ReasonBox.Text.Trim().Length == 0)
        {
            MessageText.Text = "Write why the goods are coming back.";
            return;
        }

        var condition = (ReturnCondition)(ConditionCombo.SelectedIndex + 1);
        var settlement = (SalesReturnSettlement)(SettlementCombo.SelectedIndex + 1);

        try
        {
            var creditNote = _returns.Create(new SalesReturnDraft
            {
                InvoiceId = _invoiceId,
                Date = DateOnly.FromDateTime(DateTime.Today),
                Reason = ReasonBox.Text.Trim(),
                Condition = condition,
                Settlement = settlement,
                Quantities = quantities
            });

            MessageBox.Show(
                $"Return {creditNote.Number} recorded. Credit {Amount.Format(creditNote.TotalPaise)}" +
                (settlement == SalesReturnSettlement.CashRefund
                    ? $" and cash refund {Amount.Format(creditNote.RefundPaise)}."
                    : " adjusted against Udhaar."),
                "Return recorded", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (InvalidOperationException ex)
        {
            MessageText.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _session.Logger.Error("SaleReturn", ex.ToString());
            MessageText.Text = "The return was not saved. Details are in the error log.";
        }
    }
}
