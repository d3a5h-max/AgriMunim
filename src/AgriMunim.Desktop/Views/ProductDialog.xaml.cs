using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Gst;
using AgriMunim.Core.Money;

namespace AgriMunim.Desktop.Views;

public partial class ProductDialog : Window
{
    private readonly Product _product;
    private readonly bool _isNew;

    public ProductDialog(Product? product = null)
    {
        InitializeComponent();
        _product = product ?? new Product();
        _isNew = product is null;

        Title = _isNew ? "Add product" : "Edit product";

        UnitCombo.ItemsSource = Units.All.Select(unit => new UnitOption(unit, Units.Label(unit))).ToList();
        foreach (var rate in GstRates.GoodsSlabs) RateCombo.Items.Add(new RateOption(rate));

        NameBox.Text = _product.Name;
        BrandBox.Text = _product.Brand;
        HsnBox.Text = _product.HsnCode;
        MinimumBox.Text = _product.MinimumStock.ToString(CultureInfo.InvariantCulture);
        MrpBox.Text = Rupees(_product.MrpPaise);
        PurchaseBox.Text = Rupees(_product.PurchasePricePaise);
        SellingBox.Text = Rupees(_product.SellingPricePaise);
        RequiresBatchCheck.IsChecked = _product.RequiresBatch;

        SelectUnit(_product.Unit);
        SelectRate(_product.GstRatePercent);
        SelectCategory(_product.Category);

        NameBox.Focus();
    }

    public Product Result => _product;

    private static string Rupees(long paise) => paise == 0 ? string.Empty : (paise / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    private void SelectUnit(MeasurementUnit unit)
    {
        foreach (var option in UnitCombo.Items.Cast<UnitOption>())
        {
            if (option.Unit != unit) continue;
            UnitCombo.SelectedItem = option;
            return;
        }
        UnitCombo.SelectedIndex = 0;
    }

    private void SelectRate(decimal rate)
    {
        foreach (var option in RateCombo.Items.Cast<RateOption>())
        {
            if (option.Rate != rate) continue;
            RateCombo.SelectedItem = option;
            return;
        }
        RateCombo.SelectedIndex = Math.Max(0, RateCombo.Items.Count - 2);
    }

    private void SelectCategory(string category)
    {
        foreach (var item in CategoryCombo.Items.Cast<ComboBoxItem>())
        {
            if (!string.Equals(item.Content?.ToString(), category, StringComparison.OrdinalIgnoreCase)) continue;
            item.IsSelected = true;
            return;
        }
        CategoryCombo.Text = category;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            MessageText.Text = "Product name is required.";
            return;
        }

        var category = CategoryCombo.Text?.Trim() ?? string.Empty;
        if (category.Length == 0)
        {
            MessageText.Text = "Category is required.";
            return;
        }

        if (UnitCombo.SelectedItem is not UnitOption unit || RateCombo.SelectedItem is not RateOption rate)
        {
            MessageText.Text = "Choose a unit and a GST rate.";
            return;
        }

        if (!TryRupees(MrpBox.Text, out var mrp) ||
            !TryRupees(PurchaseBox.Text, out var purchase) ||
            !TryRupees(SellingBox.Text, out var selling))
        {
            MessageText.Text = "Prices must be plain rupee amounts, for example 650 or 649.50.";
            return;
        }

        if (!decimal.TryParse(MinimumBox.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out var minimum) || minimum < 0)
        {
            MessageText.Text = "Minimum stock must be zero or more.";
            return;
        }

        _product.Name = NameBox.Text.Trim();
        _product.Brand = BrandBox.Text.Trim();
        _product.Category = category;
        _product.Unit = unit.Unit;
        _product.HsnCode = HsnBox.Text.Trim();
        _product.GstRatePercent = rate.Rate;
        _product.MrpPaise = mrp;
        _product.PurchasePricePaise = purchase;
        _product.SellingPricePaise = selling;
        _product.MinimumStock = minimum;
        _product.RequiresBatch = RequiresBatchCheck.IsChecked == true;

        if (selling > 0 && purchase > 0 && selling < purchase)
        {
            var proceed = MessageBox.Show(
                "The selling price is below the purchase price. Save anyway?",
                "Check the price",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (proceed != MessageBoxResult.Yes) return;
        }

        DialogResult = true;
    }

    private static bool TryRupees(string text, out long paise)
    {
        paise = 0;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        if (!decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var rupees) || rupees < 0)
            return false;

        paise = Amount.ToPaise(rupees);
        return true;
    }

    private sealed record UnitOption(MeasurementUnit Unit, string Label);

    private sealed record RateOption(decimal Rate)
    {
        public override string ToString() => $"{Rate}%";
    }
}
