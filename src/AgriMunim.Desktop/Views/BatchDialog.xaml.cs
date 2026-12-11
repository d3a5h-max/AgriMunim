using System.Globalization;
using System.Windows;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;

namespace AgriMunim.Desktop.Views;

public partial class BatchDialog : Window
{
    private readonly Product _product;

    public BatchDialog(Product product)
    {
        InitializeComponent();
        _product = product;
        ProductLine.Text = $"{product.Name} - {Units.Label(product.Unit)}";
        QuantityBox.Focus();
    }

    public ProductBatch? Result { get; private set; }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        if (!decimal.TryParse(QuantityBox.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0)
        {
            MessageText.Text = "Quantity must be more than zero.";
            return;
        }

        long cost = 0;
        if (!string.IsNullOrWhiteSpace(CostBox.Text))
        {
            if (!decimal.TryParse(CostBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var rupees) || rupees < 0)
            {
                MessageText.Text = "Cost must be a plain rupee amount.";
                return;
            }
            cost = Amount.ToPaise(rupees);
        }

        var manufacture = ManufacturePicker.SelectedDate is { } mfg ? DateOnly.FromDateTime(mfg) : (DateOnly?)null;
        var expiry = ExpiryPicker.SelectedDate is { } exp ? DateOnly.FromDateTime(exp) : (DateOnly?)null;

        if (manufacture is not null && expiry is not null && expiry <= manufacture)
        {
            MessageText.Text = "The expiry date must be after the manufacture date.";
            return;
        }

        Result = new ProductBatch
        {
            ProductId = _product.Id,
            BatchNumber = BatchNumberBox.Text.Trim(),
            ManufactureDate = manufacture,
            ExpiryDate = expiry,
            Quantity = quantity,
            CostPaise = cost,
            State = BatchState.Saleable,
            ReceivedAt = DateTime.UtcNow
        };

        DialogResult = true;
    }
}
