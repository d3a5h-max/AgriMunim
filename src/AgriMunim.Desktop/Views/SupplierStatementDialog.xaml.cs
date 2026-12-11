using System.Globalization;
using System.Windows;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class SupplierStatementDialog : Window
{
    private readonly SupplierRepository _suppliers;
    private readonly long _supplierId;

    public SupplierStatementDialog(AppSession session, long supplierId, string supplierName)
    {
        InitializeComponent();
        _suppliers = new SupplierRepository(session.Database);
        _supplierId = supplierId;

        TitleText.Text = $"Statement - {supplierName}";
        CloseButton.Content = "Close";

        var rows = _suppliers.Statement(supplierId);
        StatementGrid.ItemsSource = rows.Select(row => new StatementLine(row)).ToList();

        var outstanding = _suppliers.TotalOutstanding(supplierId);
        SummaryText.Text = $"{rows.Count} entries  ·  Balance now: ₹{Amount.Format(outstanding)}";
        MessageText.Text = importNote;
    }

    private const string importNote =
        "Returns marked as a credit note reduce the balance. Cash refunds from a supplier are not part of Version 1.0.";

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
