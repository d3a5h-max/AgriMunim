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

public partial class PurchasesView : UserControl
{
    private readonly AppSession _session;
    private readonly PurchaseRepository _purchases;

    public PurchasesView(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _purchases = new PurchaseRepository(session.Database);

        Heading.Text = "Purchases";
        NewButton.Content = "New purchase";
        OpenButton.Content = "Open bill";
        NewOrderButton.Content = "New order";
        ReceiveButton.Content = "Receive goods";
        CloseOrderButton.Content = "Close order";

        Refresh();
    }

    private void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var overview = _purchases.Overview(monthStart, today);

        MonthValue.Text = Amount.Format(overview.PurchasesPaise);
        OutstandingValue.Text = Amount.Format(overview.OutstandingPaise);
        OrdersValue.Text = overview.OpenOrders.ToString(CultureInfo.InvariantCulture);

        PurchaseGrid.ItemsSource = _purchases.Recent().Select(purchase => new PurchaseListRow(purchase)).ToList();
        OrderGrid.ItemsSource = _purchases.Orders().Select(order => new OrderListRow(order)).ToList();
    }

    private void OnNew(object sender, RoutedEventArgs e)
    {
        var dialog = new PurchaseDialog(_session) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        MessageBox.Show($"Purchase {dialog.Result?.Number} saved and stock updated.", "Purchase saved");
        Refresh();
    }

    private void OnOpen(object sender, RoutedEventArgs e) => OpenSelected();

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();

    private void OpenSelected()
    {
        if (PurchaseGrid.SelectedItem is not PurchaseListRow row) return;

        var dialog = new PurchaseDetailDialog(_session, row.PurchaseId) { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
        Refresh();
    }

    private void OnNewOrder(object sender, RoutedEventArgs e)
    {
        var dialog = new PurchaseOrderDialog(_session) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        MessageBox.Show($"Order {dialog.Result?.Number} saved.", "Order saved");
        Refresh();
    }

    private void OnReceive(object sender, RoutedEventArgs e) => ReceiveSelected();

    private void OnOrderDoubleClick(object sender, MouseButtonEventArgs e) => ReceiveSelected();

    private void ReceiveSelected()
    {
        if (OrderGrid.SelectedItem is not OrderListRow row) return;

        var order = _purchases.GetOrder(row.OrderId);
        if (order is null) return;

        if (order.Status != PurchaseOrderStatus.Open)
        {
            MessageBox.Show($"Order {order.Number} is already {PurchaseCalculator.Label(order.Status).ToLowerInvariant()}.",
                "Receive goods");
            return;
        }

        var dialog = new PurchaseDialog(_session, order) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        MessageBox.Show($"Goods received against {order.Number}.", "Stock updated");
        Refresh();
    }

    private void OnCloseOrder(object sender, RoutedEventArgs e)
    {
        if (OrderGrid.SelectedItem is not OrderListRow row) return;

        var answer = MessageBox.Show($"Close {row.Number} without receiving the rest?", "Close order",
            MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;

        _purchases.CloseOrder(row.OrderId);
        Refresh();
    }
}

public sealed class PurchaseListRow
{
    public PurchaseListRow(Purchase purchase)
    {
        PurchaseId = purchase.Id;
        Number = purchase.Number;
        SupplierName = purchase.SupplierName;
        BillNumber = purchase.SupplierInvoiceNumber.Length == 0 ? "-" : purchase.SupplierInvoiceNumber;
        DateText = purchase.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        TotalText = Amount.Format(purchase.GrandTotalPaise);
        BalanceText = Amount.Format(purchase.BalancePaise);
        StatusText = purchase.BalancePaise <= 0 ? "Settled" : PurchaseCalculator.Label(purchase.Status);
    }

    public long PurchaseId { get; }
    public string Number { get; }
    public string SupplierName { get; }
    public string BillNumber { get; }
    public string DateText { get; }
    public string TotalText { get; }
    public string BalanceText { get; }
    public string StatusText { get; }
}

public sealed class OrderListRow
{
    public OrderListRow(PurchaseOrder order)
    {
        OrderId = order.Id;
        Number = order.Number;
        SupplierName = order.SupplierName;
        DateText = order.OrderDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        ExpectedText = order.ExpectedDate?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "-";
        PendingText = string.Join(", ", order.Lines
            .Where(line => line.Pending > 0)
            .Select(line => $"{line.ProductName} {line.Pending.ToString("0.###", CultureInfo.InvariantCulture)}"));
        if (PendingText.Length == 0) PendingText = "-";
        StatusText = PurchaseCalculator.Label(order.Status);
    }

    public long OrderId { get; }
    public string Number { get; }
    public string SupplierName { get; }
    public string DateText { get; }
    public string ExpectedText { get; }
    public string PendingText { get; }
    public string StatusText { get; }
}
