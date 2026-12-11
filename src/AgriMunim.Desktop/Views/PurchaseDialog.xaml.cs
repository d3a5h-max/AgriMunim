using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Core.Purchases;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class PurchaseDialog : Window
{
    private readonly AppSession _session;
    private readonly PurchaseRepository _purchases;
    private readonly SupplierRepository _suppliers;
    private readonly ProductRepository _products;
    private readonly ObservableCollection<PurchaseCartRow> _cart = new();
    private readonly long? _orderId;
    private PurchaseTotals _totals;

    public PurchaseDialog(AppSession session, PurchaseOrder? order = null)
    {
        InitializeComponent();
        _session = session;
        _purchases = new PurchaseRepository(session.Database);
        _suppliers = new SupplierRepository(session.Database);
        _products = new ProductRepository(session.Database);
        _orderId = order?.Id;

        AddLineButton.Content = "Add to purchase";
        RemoveLineButton.Content = "Remove line";
        CancelButton.Content = "Cancel";
        SaveButton.Content = order is null ? "Save purchase" : "Receive into stock";
        ProductSearch.Tag = "Search product";
        Title = order is null ? "New purchase" : $"Receive {order.Number}";
        DatePicker.SelectedDate = DateTime.Today;

        var suppliers = _suppliers.List();
        SupplierCombo.ItemsSource = suppliers;
        SupplierCombo.SelectedItem = order is null
            ? suppliers.FirstOrDefault()
            : suppliers.FirstOrDefault(supplier => supplier.Id == order.SupplierId);
        SupplierCombo.IsEnabled = order is null;
        SupplierCombo.SelectionChanged += (_, _) => Recalculate();

        ProductList.ItemsSource = _products.List().Select(product => new ProductPickRow(product)).ToList();
        CartGrid.ItemsSource = _cart;
        _cart.CollectionChanged += (_, _) => Recalculate();

        if (order is not null)
        {
            foreach (var line in order.Lines.Where(line => line.Pending > 0))
            {
                var product = _products.Get(line.ProductId);
                if (product is null) continue;
                _cart.Add(new PurchaseCartRow(product)
                {
                    OrderedText = line.QuantityOrdered.ToString(CultureInfo.InvariantCulture),
                    ReceivedText = line.Pending.ToString(CultureInfo.InvariantCulture),
                    RateText = Amount.FromPaise(line.RatePaise).ToString("0.00", CultureInfo.InvariantCulture),
                    GstText = line.GstRatePercent.ToString(CultureInfo.InvariantCulture)
                });
            }
        }

        Recalculate();
    }

    public Purchase? Result { get; private set; }

    private bool InterState
    {
        get
        {
            var supplier = SupplierCombo.SelectedItem as Supplier;
            return supplier is not null && supplier.StateCode != _session.Profile.StateCode;
        }
    }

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
        _cart.Add(new PurchaseCartRow(pick.Product));
        ProductList.SelectedItem = null;
    }

    private void OnRemoveLine(object sender, RoutedEventArgs e)
    {
        if (CartGrid.SelectedItem is PurchaseCartRow row) _cart.Remove(row);
    }

    private void OnPaidChanged(object sender, TextChangedEventArgs e) => Recalculate();

    private long ReadPaid()
    {
        var text = PaidBox.Text.Trim().Replace(",", string.Empty);
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var rupees) && rupees > 0
            ? Amount.ToPaise(rupees)
            : 0;
    }

    private void Recalculate()
    {
        var lineTotals = new List<PurchaseLineTotals>();
        foreach (var row in _cart)
        {
            var draft = row.ToDraft();
            var totals = PurchaseCalculator.Line(draft, InterState, true);
            row.ShowAmount(totals.TotalPaise);
            lineTotals.Add(totals);
        }

        _totals = PurchaseCalculator.Total(lineTotals);
        TaxableText.Text = Amount.Format(_totals.TaxablePaise);
        CgstText.Text = Amount.Format(_totals.CgstPaise);
        SgstText.Text = Amount.Format(_totals.SgstPaise);
        IgstText.Text = Amount.Format(_totals.IgstPaise);
        RoundOffText.Text = (_totals.RoundOffPaise >= 0 ? "+" : "-") + Amount.Format(Math.Abs(_totals.RoundOffPaise));
        GrandTotalText.Text = Amount.Format(_totals.GrandTotalPaise);

        if (PaidBox.Text.Trim().Length == 0)
            PaidBox.Text = Amount.FromPaise(_totals.GrandTotalPaise).ToString("0.00", CultureInfo.InvariantCulture);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        if (SupplierCombo.SelectedItem is not Supplier supplier)
        {
            MessageText.Text = "Choose the supplier.";
            return;
        }

        if (_cart.Count == 0)
        {
            MessageText.Text = "Add at least one product.";
            return;
        }

        var lines = new List<PurchaseDraftLine>();
        foreach (var row in _cart)
        {
            if (!row.TryRead(out var draft, out var error))
            {
                MessageText.Text = $"{row.Label}: {error}";
                return;
            }

            if (draft.QuantityReceived > 0) lines.Add(draft);
        }

        if (lines.Count == 0)
        {
            MessageText.Text = "Enter the quantity received for at least one line.";
            return;
        }

        var paid = ReadPaid();
        var draftPurchase = new PurchaseDraft
        {
            SupplierId = supplier.Id,
            SupplierInvoiceNumber = InvoiceBox.Text,
            Date = DatePicker.SelectedDate is { } date ? DateOnly.FromDateTime(date) : DateOnly.FromDateTime(DateTime.Today),
            DueDate = DuePicker.SelectedDate is { } due ? DateOnly.FromDateTime(due) : null,
            InterState = InterState,
            TaxApplicable = true,
            FinancialYearLabel = _session.Profile.FinancialYear,
            PaidPaise = paid,
            UpdateCostPrice = UpdateCostBox.IsChecked == true,
            PurchaseOrderId = _orderId,
            Lines = lines
        };

        try
        {
            Result = _purchases.Save(draftPurchase);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentOutOfRangeException)
        {
            MessageText.Text = ex.Message;
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Purchase", ex.ToString());
            MessageText.Text = "The purchase was not saved. Details are in the error log.";
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}

public sealed class ProductPickRow
{
    public ProductPickRow(Product product) => Product = product;

    public Product Product { get; }
    public string Name => Product.Name;
    public string Detail =>
        $"{Core.Business.Units.Label(Product.Unit)} · GST {Product.GstRatePercent:0.##}% · last bought ₹{Amount.Format(Product.PurchasePricePaise)}";
}

public sealed class PurchaseCartRow : INotifyPropertyChanged
{
    private string _batchNumber = string.Empty;
    private string _expiryText = string.Empty;
    private string _orderedText = "1";
    private string _receivedText = "1";
    private string _rateText = "0.00";
    private string _gstText = "0";
    private string _amountText = "0.00";

    public PurchaseCartRow(Product product)
    {
        Product = product;
        _rateText = Amount.FromPaise(product.PurchasePricePaise).ToString("0.00", CultureInfo.InvariantCulture);
        _gstText = product.GstRatePercent.ToString(CultureInfo.InvariantCulture);
    }

    public Product Product { get; }
    public string Label => Product.Name;

    public string BatchNumber
    {
        get => _batchNumber;
        set => Set(ref _batchNumber, value);
    }

    public string ExpiryText
    {
        get => _expiryText;
        set => Set(ref _expiryText, value);
    }

    public string OrderedText
    {
        get => _orderedText;
        set => Set(ref _orderedText, value);
    }

    public string ReceivedText
    {
        get => _receivedText;
        set => Set(ref _receivedText, value);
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

    public string AmountText
    {
        get => _amountText;
        private set => Set(ref _amountText, value);
    }

    public bool TryRead(out PurchaseDraftLine draft, out string error)
    {
        draft = default;
        error = string.Empty;

        if (!TryNumber(OrderedText, out var ordered) || ordered < 0)
        {
            error = "the ordered quantity is not a number";
            return false;
        }

        if (!TryNumber(ReceivedText, out var received) || received < 0)
        {
            error = "the received quantity is not a number";
            return false;
        }

        if (received > ordered && ordered > 0)
        {
            error = "the received quantity is more than ordered";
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

        DateOnly? expiry = null;
        var expiryText = ExpiryText.Trim();
        if (expiryText.Length > 0)
        {
            if (!DateOnly.TryParseExact(expiryText, new[] { "dd-MM-yyyy", "yyyy-MM-dd", "dd/MM/yyyy" }, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed))
            {
                error = "the expiry is not a date like 31-12-2027";
                return false;
            }

            expiry = parsed;
        }

        draft = new PurchaseDraftLine(
            Product.Id,
            Product.Name,
            ordered == 0 ? received : ordered,
            received,
            BatchNumber.Trim(),
            expiry,
            Amount.ToPaise(rate),
            gst);
        return true;
    }

    public PurchaseDraftLine ToDraft()
    {
        TryRead(out var draft, out _);
        return draft;
    }

    public void ShowAmount(long paise) => AmountText = Amount.Format(paise);

    private static bool TryNumber(string text, out decimal value) =>
        decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    private void Set(ref string field, string value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
