using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class SuppliersView : UserControl
{
    private readonly AppSession _session;
    private readonly SupplierRepository _suppliers;
    private readonly PurchaseRepository _purchases;
    private List<SupplierListRow> _rows = new();

    public SuppliersView(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _suppliers = new SupplierRepository(session.Database);
        _purchases = new PurchaseRepository(session.Database);

        Heading.Text = "Suppliers";
        NewButton.Content = "New supplier";
        EditButton.Content = "Edit";
        PayButton.Content = "Record payment";
        StatementButton.Content = "Statement";
        SearchBox.Tag = "Search supplier, mobile or GSTIN";

        Refresh();
    }

    private void Refresh()
    {
        var overview = _suppliers.Overview();
        _rows = overview.Select(row => new SupplierListRow(row)).ToList();
        var term = SearchBox.Text.Trim();

        if (term.Length > 0)
            _rows = _rows
                .Where(row => row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                              || row.Mobile.Contains(term, StringComparison.OrdinalIgnoreCase))
                .ToList();

        SupplierGrid.ItemsSource = _rows;
        PurchasesValue.Text = Amount.Format(overview.Sum(row => row.TotalPurchasesPaise));
        OutstandingValue.Text = Amount.Format(overview.Sum(row => row.OutstandingPaise));
        CountValue.Text = overview.Count.ToString(CultureInfo.InvariantCulture);

        EmptyText.Text = _rows.Count == 0 ? "No suppliers yet. Add the first one." : string.Empty;
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) Refresh();
    }

    private void OnNew(object sender, RoutedEventArgs e)
    {
        var dialog = new SupplierDialog(_session) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) Refresh();
    }

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (SupplierGrid.SelectedItem is not SupplierListRow row) return;

        var supplier = _suppliers.Get(row.SupplierId);
        if (supplier is null) return;

        var dialog = new SupplierDialog(_session, supplier) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) Refresh();
    }

    private void OnPay(object sender, RoutedEventArgs e)
    {
        if (SupplierGrid.SelectedItem is not SupplierListRow row)
        {
            MessageBox.Show("Choose a supplier first.", "Record payment");
            return;
        }

        if (row.OutstandingPaise <= 0)
        {
            MessageBox.Show($"{row.Name} has nothing pending.", "Record payment");
            return;
        }

        var dialog = new SupplierPaymentDialog(_session, row.SupplierId, row.Name) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true)
        {
            MessageBox.Show($"Payment {dialog.Result?.ReceiptNumber} recorded.", "Payment saved");
            Refresh();
        }
    }

    private void OnStatement(object sender, RoutedEventArgs e)
    {
        if (SupplierGrid.SelectedItem is not SupplierListRow row) return;

        var dialog = new SupplierStatementDialog(_session, row.SupplierId, row.Name) { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
        Refresh();
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SupplierGrid.SelectedItem is SupplierListRow row)
        {
            var dialog = new SupplierPaymentDialog(_session, row.SupplierId, row.Name) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() == true) Refresh();
        }
    }
}

public sealed class SupplierListRow
{
    public SupplierListRow(SupplierRow row)
    {
        SupplierId = row.SupplierId;
        Name = row.Name;
        Mobile = row.Mobile;
        OutstandingPaise = row.OutstandingPaise;
        PurchasesText = Amount.Format(row.TotalPurchasesPaise);
        OutstandingText = Amount.Format(row.OutstandingPaise);
        LastPaymentText = row.LastPaymentDate?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "-";
    }

    public long SupplierId { get; }
    public string Name { get; }
    public string Mobile { get; }
    public long OutstandingPaise { get; }
    public string PurchasesText { get; }
    public string OutstandingText { get; }
    public string LastPaymentText { get; }
}
