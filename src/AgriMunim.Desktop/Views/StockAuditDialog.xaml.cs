using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class StockAuditDialog : Window
{
    private readonly AppSession _session;
    private readonly ProductRepository _products;
    private readonly ObservableCollection<AuditRow> _rows = new();

    public StockAuditDialog(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _products = new ProductRepository(session.Database);

        Title = session.T("stock.audit");
        Heading.Text = session.T("stock.audit");
        Hint.Text = session.T("stock.auditHint");
        ProductColumn.Header = session.T("stock.product");
        BatchColumn.Header = session.T("stock.batch");
        SystemColumn.Header = session.T("stock.systemQty");
        CountedColumn.Header = session.T("stock.counted");
        DifferenceColumn.Header = session.T("stock.difference");
        CancelButton.Content = session.T("common.cancel");
        SaveButton.Content = session.T("common.save");

        ProductColumn.Binding = new Binding(nameof(AuditRow.ProductText));
        BatchColumn.Binding = new Binding(nameof(AuditRow.BatchNumber));
        SystemColumn.Binding = new Binding(nameof(AuditRow.SystemText));
        CountedColumn.Binding = new Binding(nameof(AuditRow.CountedText)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged };
        DifferenceColumn.Binding = new Binding(nameof(AuditRow.DifferenceText));

        AuditGrid.ItemsSource = _rows;
        Load();
    }

    private void Load()
    {
        _rows.Clear();

        foreach (var product in _products.List())
        {
            var batches = _products.Batches(product.Id).Where(batch => batch.State == BatchState.Saleable).ToList();
            if (batches.Count == 0) continue;

            foreach (var batch in batches)
            {
                var number = string.IsNullOrWhiteSpace(batch.BatchNumber) ? "-" : batch.BatchNumber;
                _rows.Add(new AuditRow(session: _session, product, batch, number));
            }
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!ApplyCounts()) return;

        DialogResult = true;
    }

    internal bool ApplyCounts()
    {
        MessageText.Text = string.Empty;
        var note = string.Format(_session.T("stock.auditNote"), DateTime.Today.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));

        var pending = new List<(AuditRow Row, decimal Change)>();
        foreach (var row in _rows)
        {
            if (row.CountedText.Trim().Length == 0) continue;
            if (!row.TryGetChange(out var change))
            {
                MessageText.Text = _session.T("stock.auditInvalid");
                return false;
            }
            if (change != 0) pending.Add((row, change));
        }

        if (pending.Count == 0)
        {
            MessageText.Text = _session.T("stock.auditNothing");
            return false;
        }

        AuditGrid.CommitEdit();
        try
        {
            foreach (var (row, change) in pending)
            {
                _products.ApplyMovement(row.Product.Id, row.Batch.Id, StockMovementType.Adjustment, change, note);
                row.Batch.Quantity += change;
                row.CountedText = string.Empty;
            }
        }
        catch (Exception ex)
        {
            _session.Logger.Error("StockAudit", ex.ToString());
            MessageText.Text = _session.T("stock.auditFailed");
            return false;
        }

        MessageText.Text = string.Format(_session.T("stock.auditSaved"), pending.Count);
        return true;
    }

    private sealed class AuditRow : INotifyPropertyChanged
    {
        private readonly AppSession _session;
        private string _countedText = string.Empty;

        public AuditRow(AppSession session, Product product, ProductBatch batch, string batchNumber)
        {
            _session = session;
            Product = product;
            Batch = batch;
            BatchNumber = batchNumber;
        }

        public Product Product { get; }
        public ProductBatch Batch { get; }
        public string BatchNumber { get; }

        public string ProductText => $"{Product.Name} ({Units.Label(Product.Unit)})";

        public string SystemText => Batch.Quantity.ToString("0.###", CultureInfo.InvariantCulture);

        public string CountedText
        {
            get => _countedText;
            set
            {
                if (_countedText == value) return;
                _countedText = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DifferenceText));
            }
        }

        public string DifferenceText
        {
            get
            {
                if (_countedText.Trim().Length == 0 || !TryGetChange(out var change)) return string.Empty;
                return change > 0
                    ? "+" + change.ToString("0.###", CultureInfo.InvariantCulture)
                    : change.ToString("0.###", CultureInfo.InvariantCulture);
            }
        }

        public bool TryGetChange(out decimal change)
        {
            change = 0;
            if (!decimal.TryParse(_countedText.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var counted)) return false;
            if (counted < 0) return false;
            change = counted - Batch.Quantity;
            return true;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
