using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class StockView : UserControl
{
    private readonly AppSession _session;
    private readonly ProductRepository _products;
    private List<ProductRow> _rows = new();

    public StockView(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _products = new ProductRepository(session.Database);

        SearchBox.Tag = session.T("stock.search");
        AddProductButton.Content = session.T("stock.addProduct");
        AddBatchButton.Content = session.T("stock.addBatch");
        EditButton.Content = session.T("stock.editProduct");
        AdjustButton.Content = session.T("stock.adjust");
        AuditButton.Content = session.T("stock.audit");
        WriteOffButton.Content = session.T("stock.writeOff");
        BatchesTitle.Text = session.T("stock.batches");

        Refresh();
    }

    private DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private void Refresh(long? keepSelected = null)
    {
        var search = SearchBox.Text.Trim();
        _rows = _products.List(search)
            .Select(product => new ProductRow(product, _products.TotalStock(product.Id)))
            .ToList();

        ProductGrid.ItemsSource = _rows;
        ProductsEmpty.Text = _session.T("stock.noProducts");
        ProductsEmpty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var selected = keepSelected is not null
            ? _rows.FirstOrDefault(row => row.Product.Id == keepSelected)
            : _rows.FirstOrDefault();

        ProductGrid.SelectedItem = selected;
        if (selected is null) ShowBatches(null);

        UpdateAlerts();
    }

    private void UpdateAlerts()
    {
        var low = _rows.Count(row => row.Product.MinimumStock > 0 && row.Stock < row.Product.MinimumStock);

        var expiring = 0;
        foreach (var row in _rows)
        {
            expiring += _products.Batches(row.Product.Id).Count(batch =>
                ExpiryRules.Status(batch.ExpiryDate, Today) is ExpiryStatus.Warning or ExpiryStatus.Critical);
        }

        var parts = new List<string>();
        if (low > 0) parts.Add(string.Format(_session.T("stock.lowStock"), low));
        if (expiring > 0) parts.Add(string.Format(_session.T("stock.expiring"), expiring));
        AlertText.Text = parts.Count == 0 ? _session.T("stock.allGood") : string.Join("  |  ", parts);

        AlertStrip.Background = low > 0 || expiring > 0
            ? (System.Windows.Media.Brush)FindResource("BrandTint")
            : System.Windows.Media.Brushes.Transparent;
        AlertStrip.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProductGrid.SelectedItem is ProductRow row) ShowBatches(row.Product);
    }

    private void ShowBatches(Product? product)
    {
        AddBatchButton.IsEnabled = product is not null;
        EditButton.IsEnabled = product is not null;
        AdjustButton.IsEnabled = product is not null;
        WriteOffButton.IsEnabled = product is not null;

        if (product is null)
        {
            BatchList.ItemsSource = null;
            BatchesHint.Text = _session.T("stock.selectProduct");
            BatchesHint.Visibility = Visibility.Visible;
            return;
        }

        var batches = _products.Batches(product.Id);
        BatchesHint.Text = batches.Count == 0 ? _session.T("stock.noBatches") : string.Empty;
        BatchesHint.Visibility = batches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        BatchList.ItemsSource = batches.Select(batch =>
        {
            var status = ExpiryRules.Status(batch.ExpiryDate, Today);
            var stateText = batch.State == BatchState.Saleable ? string.Empty : $" ({batch.State})";
            return new BatchRow
            {
                Title = $"{(string.IsNullOrWhiteSpace(batch.BatchNumber) ? "Batch" : batch.BatchNumber)} - {batch.Quantity.ToString("0.###", CultureInfo.InvariantCulture)} {Units.Label(product.Unit)}{stateText}",
                Detail = batch.CostPaise > 0 ? $"Cost Rs {Amount.Format(batch.CostPaise)}" : string.Empty,
                Expiry = batch.ExpiryDate is null
                    ? string.Empty
                    : status switch
                    {
                        ExpiryStatus.Expired => $"Expired on {batch.ExpiryDate:dd MMM yyyy}",
                        ExpiryStatus.Critical => $"Expires in {ExpiryRules.DaysToExpiry(batch.ExpiryDate, Today)} day(s) - {batch.ExpiryDate:dd MMM yyyy}",
                        _ => $"Expires {batch.ExpiryDate:dd MMM yyyy}"
                    }
            };
        }).ToList();
    }

    private void OnAuditStock(object sender, RoutedEventArgs e)
    {
        var dialog = new StockAuditDialog(_session) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        Refresh();
    }

    private void OnAddProduct(object sender, RoutedEventArgs e)
    {
        var dialog = new ProductDialog { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        var id = _products.Add(dialog.Result);

        if (dialog.Result.RequiresBatch)
        {
            var batchDialog = new BatchDialog(_products.Get(id)!) { Owner = Window.GetWindow(this) };
            if (batchDialog.ShowDialog() == true && batchDialog.Result is not null)
                _products.AddBatch(batchDialog.Result);
        }

        Refresh(id);
    }

    private void OnAdjustStock(object sender, RoutedEventArgs e) => OpenAdjust(null, 0);

    private void OnWriteOffBatch(object sender, RoutedEventArgs e)
    {
        if (ProductGrid.SelectedItem is not ProductRow row) return;

        var target = _products.Batches(row.Product.Id).FirstOrDefault(batch => batch.Quantity > 0);
        if (target is null)
        {
            BatchesHint.Text = _session.T("stock.noBatches");
            BatchesHint.Visibility = Visibility.Visible;
            return;
        }

        OpenAdjust(target.Id, 2);
    }

    private void OpenAdjust(long? batchId, int reasonIndex)
    {
        if (ProductGrid.SelectedItem is not ProductRow row) return;

        var dialog = new StockAdjustDialog(_session, row.Product, batchId, reasonIndex) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        Refresh(row.Product.Id);
    }

    private void OnEditProduct(object sender, RoutedEventArgs e)
    {
        if (ProductGrid.SelectedItem is not ProductRow row) return;

        var dialog = new ProductDialog(row.Product) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        _products.Update(dialog.Result);
        Refresh(dialog.Result.Id);
    }

    private void OnAddBatch(object sender, RoutedEventArgs e)
    {
        if (ProductGrid.SelectedItem is not ProductRow row) return;

        var dialog = new BatchDialog(row.Product) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _products.AddBatch(dialog.Result, StockMovementType.Purchase);
        Refresh(row.Product.Id);
    }

    private sealed record ProductRow(Product Product, decimal Stock)
    {
        public string Name => Product.Name;
        public string Brand => Product.Brand;
        public string Category => Product.Category;
        public string UnitLabel => Units.Label(Product.Unit);
        public string StockText => Stock.ToString("0.###", CultureInfo.InvariantCulture);
        public string MinimumText => Product.MinimumStock.ToString("0.###", CultureInfo.InvariantCulture);
        public string SellingText => Amount.Format(Product.SellingPricePaise);
        public string GstText => $"{Product.GstRatePercent}%";
    }

    private sealed class BatchRow
    {
        public string Title { get; init; } = string.Empty;
        public string Detail { get; init; } = string.Empty;
        public string Expiry { get; init; } = string.Empty;
    }
}
