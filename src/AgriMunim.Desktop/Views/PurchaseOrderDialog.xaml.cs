using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class PurchaseOrderDialog : Window
{
    private readonly AppSession _session;
    private readonly PurchaseRepository _purchases;
    private readonly ProductRepository _products;
    private readonly ObservableCollection<OrderLineRow> _lines = new();

    public PurchaseOrderDialog(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _purchases = new PurchaseRepository(session.Database);
        _products = new ProductRepository(session.Database);

        AddLineButton.Content = "Add to order";
        RemoveLineButton.Content = "Remove line";
        CancelButton.Content = "Cancel";
        SaveButton.Content = "Save order";
        ProductSearch.Tag = "Search product";
        DatePicker.SelectedDate = DateTime.Today;

        SupplierCombo.ItemsSource = new SupplierRepository(session.Database).List();
        SupplierCombo.SelectedIndex = 0;

        ProductList.ItemsSource = _products.List().Select(product => new ProductPickRow(product)).ToList();
        CartGrid.ItemsSource = _lines;
    }

    public PurchaseOrder? Result { get; private set; }

    private void OnProductSearch(object sender, TextChangedEventArgs e)
    {
        ProductList.ItemsSource = _products.List(ProductSearch.Text).Select(product => new ProductPickRow(product)).ToList();
    }

    private void OnProductDoubleClick(object sender, MouseButtonEventArgs e) => OnAddLine(sender, e);

    private void OnAddLine(object sender, RoutedEventArgs e)
    {
        if (ProductList.SelectedItem is not ProductPickRow pick)
        {
            MessageText.Text = "Choose a product on the left first.";
            return;
        }

        MessageText.Text = string.Empty;
        _lines.Add(new OrderLineRow(pick.Product));
        ProductList.SelectedItem = null;
    }

    private void OnRemoveLine(object sender, RoutedEventArgs e)
    {
        if (CartGrid.SelectedItem is OrderLineRow row) _lines.Remove(row);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        if (SupplierCombo.SelectedItem is not Supplier supplier)
        {
            MessageText.Text = "Choose the supplier.";
            return;
        }

        if (_lines.Count == 0)
        {
            MessageText.Text = "Add at least one product.";
            return;
        }

        var lines = new List<PurchaseOrderLineDraft>();
        foreach (var row in _lines)
        {
            if (!row.TryRead(out var line, out var error))
            {
                MessageText.Text = $"{row.Label}: {error}";
                return;
            }

            lines.Add(line);
        }

        try
        {
            _purchases.CreateOrder(new PurchaseOrderDraft
            {
                SupplierId = supplier.Id,
                OrderDate = DatePicker.SelectedDate is { } date ? DateOnly.FromDateTime(date) : DateOnly.FromDateTime(DateTime.Today),
                ExpectedDate = ExpectedPicker.SelectedDate is { } expected ? DateOnly.FromDateTime(expected) : null,
                FinancialYearLabel = _session.Profile.FinancialYear,
                Lines = lines
            });

            var order = _purchases.Orders().First();
            Result = order;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentOutOfRangeException)
        {
            MessageText.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Purchase order", ex.ToString());
            MessageText.Text = "The order was not saved. Details are in the error log.";
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}

public sealed class OrderLineRow : INotifyPropertyChanged
{
    private string _quantityText = "1";
    private string _rateText = "0.00";
    private string _gstText = "0";

    public OrderLineRow(Product product)
    {
        Product = product;
        _rateText = Amount.FromPaise(product.PurchasePricePaise).ToString("0.00", CultureInfo.InvariantCulture);
        _gstText = product.GstRatePercent.ToString(CultureInfo.InvariantCulture);
    }

    public Product Product { get; }
    public string Label => Product.Name;

    public string QuantityText
    {
        get => _quantityText;
        set => Set(ref _quantityText, value);
    }

    public string RateText
    {
        get => _rateText;
        set => Set(ref _rateText, value);
    }

    public string GstText
    {
        get => _gstText;
        set => Set(ref _gstText, value);
    }

    public bool TryRead(out PurchaseOrderLineDraft line, out string error)
    {
        line = default;
        error = string.Empty;

        if (!decimal.TryParse(QuantityText.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0)
        {
            error = "the quantity must be more than zero";
            return false;
        }

        if (!decimal.TryParse(RateText.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) || rate < 0)
        {
            error = "the rate is not a rupee amount";
            return false;
        }

        if (!decimal.TryParse(GstText.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var gst) || gst is < 0 or > 100)
        {
            error = "the GST rate must be between 0 and 100";
            return false;
        }

        line = new PurchaseOrderLineDraft(Product.Id, Product.Name, quantity, Amount.ToPaise(rate), gst);
        return true;
    }

    private void Set(ref string field, string value, [CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
