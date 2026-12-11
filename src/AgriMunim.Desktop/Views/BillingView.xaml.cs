using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Billing;
using AgriMunim.Core.Localization;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class BillingView : UserControl
{
    private readonly AppSession _session;
    private readonly ProductRepository _products;
    private readonly CustomerRepository _customers;
    private readonly BillingRepository _billing;
    private readonly HeldBillRepository _heldBills;
    private readonly ObservableCollection<CartRow> _cart = new();
    private readonly List<BillPayment> _splitPayments = new();
    private InvoiceTotals _totals;
    private List<Customer> _customerList = new();
    private bool _paidEdited;
    private bool _changingMode;

    public BillingView(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _products = new ProductRepository(session.Database);
        _customers = new CustomerRepository(session.Database);
        _billing = new BillingRepository(session.Database);
        _heldBills = new HeldBillRepository(session.Database);

        AddCustomerButton.Content = "Add customer";
        AddLineButton.Content = "Add to bill";
        RemoveLineButton.Content = "Remove line";
        SaveBillButton.Content = "Save bill";
        RefreshBillsButton.Content = "Refresh";
        SplitButton.Content = "Split...";
        var t = (string key) => AppStrings.T(_session.Profile.Language, key);
        HoldBillButton.Content = t("billing.hold");
        ResumeHeldButton.Content = t("billing.resume");
        RemoveHeldButton.Content = t("billing.removeHeld");
        HeldHint.Text = t("billing.heldHint");
        HeldTab.Header = t("billing.heldBills");
        HeldEmpty.Text = t("billing.noHeld");
        HeldGrid.Columns[0].Header = t("billing.heldAt");
        HeldGrid.Columns[1].Header = t("invoice.customer");
        HeldGrid.Columns[2].Header = t("billing.products");
        HeldGrid.Columns[3].Header = t("billing.approxTotal") + " (Rs)";
        ProductSearch.Tag = "Search products";
        BillsHint.Text = "Double-click a bill to open or cancel it.";

        CartGrid.ItemsSource = _cart;
        Tabs.SelectedIndex = 0;

        LoadCustomers();
        LoadProducts();
        RefreshBills();
        RefreshHeldBills();
        Recalculate();
    }

    private bool TaxApplicable => _session.Profile.GstRegistrationType != GstRegistrationType.Composition;

    private bool InterState => SupplyCombo.SelectedIndex == 1;

    private void LoadCustomers()
    {
        _customerList = _customers.List().ToList();
        var options = new List<Customer> { new() { Id = 0, Name = "Walk-in customer" } };
        options.AddRange(_customerList);
        CustomerCombo.ItemsSource = options;
        CustomerCombo.SelectedIndex = 0;
    }

    private void LoadProducts()
    {
        var term = ProductSearch.Text.Trim();
        var rows = _products.List(term)
            .Select(product =>
            {
                var stock = _products.TotalStock(product.Id);
                return new ProductPick(
                    product,
                    product.Name,
                    $"{product.Brand} {product.Category} - stock {stock.ToString("0.###", CultureInfo.InvariantCulture)}",
                    Amount.Format(product.SellingPricePaise > 0 ? product.SellingPricePaise : product.MrpPaise));
            })
            .ToList();

        ProductList.ItemsSource = rows;
    }

    private void OnProductSearch(object sender, TextChangedEventArgs e) => LoadProducts();

    private void OnProductDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => OnAddLine(sender, e);

    private void OnAddLine(object sender, RoutedEventArgs e)
    {
        if (ProductList.SelectedItem is not ProductPick pick) return;

        var existing = _cart.FirstOrDefault(row => row.Product.Id == pick.Product.Id);
        if (existing is not null)
        {
            existing.Quantity += 1;
        }
        else
        {
            var row = new CartRow(pick.Product);
            row.PropertyChanged += (_, _) => Recalculate();
            _cart.Add(row);
        }

        Recalculate();
    }

    private void OnRemoveLine(object sender, RoutedEventArgs e)
    {
        if (CartGrid.SelectedItem is not CartRow row) return;
        _cart.Remove(row);
        Recalculate();
    }

    private void Recalculate()
    {
        var lines = new List<LineTotals>();
        foreach (var row in _cart)
        {
            if (row.Quantity <= 0 || row.RateRupees < 0 || row.DiscountRupees < 0)
            {
                row.AmountText = "-";
                continue;
            }

            try
            {
                var line = InvoiceCalculator.Line(
                    new DraftLine(row.RatePaise, row.Quantity, row.DiscountPaise, row.Product.GstRatePercent),
                    InterState,
                    TaxApplicable);
                row.AmountText = Amount.Format(line.TotalPaise);
                lines.Add(line);
            }
            catch (ArgumentOutOfRangeException)
            {
                row.AmountText = "-";
            }
        }

        _totals = InvoiceCalculator.Total(lines);

        TaxableText.Text = Amount.Format(_totals.TaxablePaise);
        CgstText.Text = Amount.Format(_totals.CgstPaise);
        SgstText.Text = Amount.Format(_totals.SgstPaise);
        IgstText.Text = Amount.Format(_totals.IgstPaise);
        RoundOffText.Text = Amount.Format(_totals.RoundOffPaise);
        GrandTotalText.Text = Amount.Format(_totals.GrandTotalPaise);

        if (!_paidEdited)
            SetPaid(_totals.GrandTotalPaise);

        UpdateUdhaarPreview();
    }

    private void OnPaidChanged(object sender, TextChangedEventArgs e)
    {
        if (_changingMode) return;
        _paidEdited = true;
        UpdateUdhaarPreview();
    }

    private void OnPaymentModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _changingMode) return;
        _splitPayments.Clear();

        switch (PaymentCombo.SelectedIndex)
        {
            case 3:
                OnSplitPayment(sender, new RoutedEventArgs());
                break;
            case 4:
                SetPaid(0);
                break;
            default:
                SetPaid(_totals.GrandTotalPaise);
                break;
        }
    }

    private void OnSplitPayment(object sender, RoutedEventArgs e)
    {
        var dialog = new SplitPaymentDialog(_totals.GrandTotalPaise, _splitPayments) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        _splitPayments.Clear();
        _splitPayments.AddRange(dialog.Result);

        _changingMode = true;
        PaymentCombo.SelectedIndex = 3;
        _changingMode = false;

        SetPaid(_splitPayments.Sum(payment => payment.AmountPaise));
    }

    private void SetPaid(long paise)
    {
        _changingMode = true;
        PaidBox.Text = Amount.FromPaise(paise).ToString("0.00", CultureInfo.InvariantCulture);
        _changingMode = false;
        _paidEdited = true;
        UpdateUdhaarPreview();
    }

    private void UpdateUdhaarPreview()
    {
        if (UdhaarPreviewText is null || _cart.Count == 0)
        {
            if (UdhaarPreviewText is not null) UdhaarPreviewText.Text = string.Empty;
            return;
        }

        var remaining = Math.Max(0, _totals.GrandTotalPaise - ReadPaid());
        UdhaarPreviewText.Text = remaining > 0
            ? $"Udhaar ₹{Amount.Format(remaining)}"
            : "Fully paid";
    }

    private long ReadPaid()
    {
        var text = PaidBox.Text.Trim().Replace(",", string.Empty);
        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var rupees) || rupees < 0)
            return 0;
        return Amount.ToPaise(rupees);
    }

    private void OnAddCustomer(object sender, RoutedEventArgs e)
    {
        var dialog = new CustomerDialog { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        var id = _customers.Add(dialog.Result);
        LoadCustomers();
        foreach (var customer in CustomerCombo.ItemsSource.Cast<Customer>())
        {
            if (customer.Id != id) continue;
            CustomerCombo.SelectedItem = customer;
            break;
        }
    }

    private void OnSaveBill(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        if (_cart.Count == 0)
        {
            MessageText.Text = "Add at least one item to the bill.";
            return;
        }

        if (_cart.Any(row => row.Quantity <= 0))
        {
            MessageText.Text = "Every line needs a quantity above zero.";
            return;
        }

        var customer = CustomerCombo.SelectedItem as Customer;
        var mode = PaymentCombo.SelectedIndex switch
        {
            1 => PaymentMode.Upi,
            2 => PaymentMode.Card,
            4 => PaymentMode.Udhaar,
            _ => PaymentMode.Cash
        };

        var paid = ReadPaid();
        if (paid > _totals.GrandTotalPaise)
        {
            MessageText.Text = $"The amount received is more than the bill total of ₹{Amount.Format(_totals.GrandTotalPaise)}.";
            return;
        }

        var remaining = _totals.GrandTotalPaise - paid;
        if (remaining > 0 && customer is not { Id: > 0 })
        {
            MessageText.Text = "Choose a customer before leaving part of this bill as Udhaar.";
            return;
        }

        if (_splitPayments.Count > 0)
        {
            var splitSum = _splitPayments.Sum(payment => payment.AmountPaise);
            if (splitSum != paid)
            {
                MessageText.Text = $"The split adds up to ₹{Amount.Format(splitSum)} but the amount received is ₹{Amount.Format(paid)}.";
                return;
            }
        }

        DateOnly? dueDate = null;
        if (remaining > 0)
        {
            var days = 15;
            var typed = DueDaysBox.Text.Trim();
            if (typed.Length > 0 && (!int.TryParse(typed, out days) || days < 0 || days > 365))
            {
                MessageText.Text = "Enter the credit days as a whole number between 0 and 365.";
                return;
            }

            dueDate = DateOnly.FromDateTime(DateTime.Today).AddDays(days);
        }

        var draft = new InvoiceDraft
        {
            Date = DateOnly.FromDateTime(DateTime.Today),
            CustomerId = customer is { Id: > 0 } ? customer.Id : null,
            CustomerName = customer?.Name ?? "Walk-in customer",
            InterState = InterState,
            TaxApplicable = TaxApplicable,
            Prefix = _session.Profile.InvoicePrefix,
            FinancialYearLabel = string.IsNullOrWhiteSpace(_session.Profile.FinancialYear)
                ? Core.Business.FinancialYear.Containing(DateOnly.FromDateTime(DateTime.Today)).Label
                : _session.Profile.FinancialYear,
            PaymentMode = mode,
            PaidPaise = paid,
            Payments = _splitPayments.ToList(),
            DueDate = dueDate,
            Lines = _cart
                .Select(row => new BillLineRequest(row.Product.Id, row.Quantity, row.RatePaise, row.DiscountPaise))
                .ToList()
        };

        var invoice = TrySave(draft);
        if (invoice is null)
        {
            var overrideStock = MessageBox.Show(
                "There is not enough saleable stock for this bill.\n\nSave it anyway and let stock go negative?",
                "Stock check",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (overrideStock != MessageBoxResult.Yes) return;

            invoice = TrySave(new InvoiceDraft
            {
                Date = draft.Date,
                CustomerId = draft.CustomerId,
                CustomerName = draft.CustomerName,
                InterState = draft.InterState,
                TaxApplicable = draft.TaxApplicable,
                Prefix = draft.Prefix,
                FinancialYearLabel = draft.FinancialYearLabel,
                PaymentMode = draft.PaymentMode,
                PaidPaise = draft.PaidPaise,
                Payments = draft.Payments,
                DueDate = draft.DueDate,
                AllowNegativeStock = true,
                Lines = draft.Lines
            });

            if (invoice is null) return;
        }

        try
        {
            InvoiceFiles.Save(_session, invoice);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("BillingPdf", ex.ToString());
        }

        MessageText.Text = $"Saved bill {invoice.Number} for {Amount.Format(invoice.GrandTotalPaise)}. " +
                           "Open it from recent bills to print or save the PDF.";
        _cart.Clear();
        Recalculate();
        LoadProducts();
        RefreshBills();
    }

    private Invoice? TrySave(InvoiceDraft draft)
    {
        try
        {
            return _billing.Save(draft);
        }
        catch (InvalidOperationException ex)
        {
            MessageText.Text = ex.Message;
            _session.Logger.Info("Billing", ex.Message);
            return null;
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Billing", ex.ToString());
            MessageText.Text = "The bill was not saved. Details are in the error log.";
            return null;
        }
    }

    private void RefreshBills()
    {
        var bills = _billing.Recent(100)
            .Select(bill => new BillRow(bill))
            .ToList();

        BillsGrid.ItemsSource = bills;
        BillsEmpty.Visibility = bills.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRefreshBills(object sender, RoutedEventArgs e) => RefreshBills();

    private void OnHoldBill(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;
        var customer = CustomerCombo.SelectedItem as Customer;
        var lines = _cart
            .Where(row => row.Quantity > 0)
            .Select(row => new HeldBillLine(
                row.Product.Id,
                row.Quantity,
                (long)Math.Round(row.RateRupees * 100),
                (long)Math.Round(row.DiscountRupees * 100)))
            .ToList();

        if (lines.Count == 0)
        {
            MessageText.Text = AppStrings.T(_session.Profile.Language, "billing.holdEmpty");
            return;
        }

        try
        {
            _heldBills.Save(
                customer is { Id: > 0 } ? customer.Id : null,
                customer?.Name ?? "Walk-in customer",
                lines,
                _totals.GrandTotalPaise);

            _cart.Clear();
            Recalculate();
            RefreshHeldBills();
            MessageText.Text = AppStrings.T(_session.Profile.Language, "billing.held");
        }
        catch (Exception ex)
        {
            _session.Logger.Error("BillingHold", ex.ToString());
            MessageText.Text = "The bill could not be held. Details are in the error log.";
        }
    }

    private void OnResumeHeld(object sender, RoutedEventArgs e)
    {
        if (HeldGrid.SelectedItem is not HeldRow row)
        {
            MessageText.Text = "Select a held bill first.";
            return;
        }

        Resume(row.Id);
    }

    private void OnResumeHeldDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (HeldGrid.SelectedItem is HeldRow row) Resume(row.Id);
    }

    private void Resume(long id)
    {
        var bill = _heldBills.Get(id);
        if (bill is null)
        {
            MessageText.Text = AppStrings.T(_session.Profile.Language, "billing.heldMissing");
            RefreshHeldBills();
            return;
        }

        var rows = new List<CartRow>();
        var missing = new List<string>();
        foreach (var line in bill.Lines)
        {
            var product = _products.Get(line.ProductId);
            if (product is null)
            {
                missing.Add($"#{line.ProductId}");
                continue;
            }

            var cartRow = new CartRow(product)
            {
                Quantity = line.Quantity,
                RateRupees = line.RatePaise / 100m,
                DiscountRupees = line.DiscountPaise / 100m
            };
            cartRow.PropertyChanged += (_, _) => Recalculate();
            rows.Add(cartRow);
        }

        if (missing.Count > 0)
        {
            MessageText.Text = $"Some products in this held bill no longer exist ({string.Join(", ", missing)}). " +
                               "The held bill was kept.";
            return;
        }

        _cart.Clear();
        foreach (var cartRow in rows) _cart.Add(cartRow);

        if (bill.CustomerId is { } customerId &&
            CustomerCombo.ItemsSource is IEnumerable<Customer> options)
        {
            var customer = options.FirstOrDefault(option => option.Id == customerId);
            if (customer is not null) CustomerCombo.SelectedItem = customer;
        }

        _heldBills.Remove(id);
        Recalculate();
        RefreshHeldBills();
        Tabs.SelectedIndex = 0;
        MessageText.Text = $"Held bill resumed with {rows.Count} item(s).";
    }

    private void OnRemoveHeld(object sender, RoutedEventArgs e)
    {
        if (HeldGrid.SelectedItem is not HeldRow row) return;
        if (MessageBox.Show("Remove this held bill? It cannot be resumed afterwards.",
                "Remove held bill", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        _heldBills.Remove(row.Id);
        RefreshHeldBills();
        MessageText.Text = AppStrings.T(_session.Profile.Language, "billing.heldRemoved");
    }

    private void RefreshHeldBills()
    {
        var rows = _heldBills.List()
            .Select(bill => new HeldRow(
                bill.Id,
                bill.CreatedAt.ToLocalTime().ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture),
                string.IsNullOrWhiteSpace(bill.CustomerName) ? "Walk-in customer" : bill.CustomerName,
                bill.LineCount,
                Amount.Format(bill.ApproxTotalPaise)))
            .ToList();

        HeldGrid.ItemsSource = rows;
        HeldEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOpenBill(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (BillsGrid.SelectedItem is not BillRow row) return;

        var dialog = new InvoiceDialog(_session, row.Summary.Id) { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();

        RefreshBills();
        LoadProducts();
    }

    private sealed record ProductPick(Product Product, string Name, string Detail, string PriceText);

    private sealed record HeldRow(long Id, string HeldAtText, string CustomerName, int LineCount, string ApproxTotalText);

    private sealed class BillRow
    {
        public BillRow(InvoiceSummary summary)
        {
            Summary = summary;
            Number = summary.Number;
            DateText = summary.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
            CustomerName = summary.CustomerName;
            TotalText = Amount.Format(summary.GrandTotalPaise);
            PaidText = Amount.Format(summary.PaidPaise);
            ModeText = summary.PaymentMode.ToString();
            StatusText = summary.Status == InvoiceStatus.Cancelled ? "Cancelled" : "Active";
        }

        public InvoiceSummary Summary { get; }
        public string Number { get; }
        public string DateText { get; }
        public string CustomerName { get; }
        public string TotalText { get; }
        public string PaidText { get; }
        public string ModeText { get; }
        public string StatusText { get; }
    }
}

/// <summary>A line being typed into a bill. Editing quantity, rate or discount raises a change
/// so the totals panel recalculates immediately.</summary>
public sealed class CartRow : INotifyPropertyChanged
{
    private decimal _quantity = 1;
    private decimal _rateRupees;
    private decimal _discountRupees;

    public CartRow(Product product)
    {
        Product = product;
        _rateRupees = (product.SellingPricePaise > 0 ? product.SellingPricePaise : product.MrpPaise) / 100m;
    }

    public Product Product { get; }

    public decimal Quantity
    {
        get => _quantity;
        set { if (_quantity == value) return; _quantity = value; OnPropertyChanged(); }
    }

    public decimal RateRupees
    {
        get => _rateRupees;
        set { if (_rateRupees == value) return; _rateRupees = value; OnPropertyChanged(); }
    }

    public decimal DiscountRupees
    {
        get => _discountRupees;
        set { if (_discountRupees == value) return; _discountRupees = value; OnPropertyChanged(); }
    }

    private string _amountText = string.Empty;

    public string AmountText
    {
        get => _amountText;
        set
        {
            if (_amountText == value) return;
            _amountText = value;
            OnPropertyChanged();
        }
    }

    public string Label => Product.Name;

    public string GstText => $"{Product.GstRatePercent}%";

    public long RatePaise => Amount.ToPaise(RateRupees);

    public long DiscountPaise => Amount.ToPaise(DiscountRupees);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
