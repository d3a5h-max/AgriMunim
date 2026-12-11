using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Domain;

namespace AgriMunim.Desktop.Views;

public partial class CustomerDialog : Window
{
    private readonly Customer _customer;

    public CustomerDialog(Customer? customer = null)
    {
        InitializeComponent();
        _customer = customer ?? new Customer();
        Title = customer is null ? "Add customer" : "Edit customer";

        NameBox.Text = _customer.Name;
        MobileBox.Text = _customer.Mobile;
        VillageBox.Text = _customer.Village;
        NotesBox.Text = _customer.Notes;

        foreach (var item in CategoryCombo.Items.Cast<ComboBoxItem>())
        {
            if (!string.Equals(item.Content?.ToString(), _customer.Category, StringComparison.OrdinalIgnoreCase)) continue;
            item.IsSelected = true;
            break;
        }
        CategoryCombo.Text = _customer.Category;

        NameBox.Focus();
    }

    public Customer Result => _customer;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;

        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            MessageText.Text = "Name is required.";
            return;
        }

        var mobile = MobileBox.Text.Trim();
        if (mobile.Length > 0 && (mobile.Length != 10 || !mobile.All(char.IsAsciiDigit)))
        {
            MessageText.Text = "Mobile number must be 10 digits, or left blank.";
            return;
        }

        _customer.Name = NameBox.Text.Trim();
        _customer.Mobile = mobile;
        _customer.Village = VillageBox.Text.Trim();
        _customer.Category = CategoryCombo.Text?.Trim() ?? string.Empty;
        _customer.Notes = NotesBox.Text.Trim();

        DialogResult = true;
    }
}
