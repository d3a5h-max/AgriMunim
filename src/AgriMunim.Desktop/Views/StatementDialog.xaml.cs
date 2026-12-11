using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class StatementDialog : Window
{
    private readonly AppSession _session;
    private readonly PaymentRepository _payments;
    private readonly long _customerId;
    private readonly string _customerName;
    private readonly string _mobile;

    public StatementDialog(AppSession session, long customerId, string customerName, string mobile)
    {
        InitializeComponent();
        _session = session;
        _payments = new PaymentRepository(session.Database);
        _customerId = customerId;
        _customerName = customerName;
        _mobile = mobile;

        TitleText.Text = $"Statement - {customerName}";
        RemindButton.Content = "Send reminder";
        CloseButton.Content = "Close";
        MessageText.Text = "Refunds and rate differences are not part of Version 1.0.";

        Load();
    }

    private void Load()
    {
        var from = FromPicker.SelectedDate is { } fromDate ? DateOnly.FromDateTime(fromDate) : (DateOnly?)null;
        var to = ToPicker.SelectedDate is { } toDate ? DateOnly.FromDateTime(toDate) : (DateOnly?)null;

        var rows = _payments.Statement(_customerId, from, to)
            .Select(row => new StatementLine(row))
            .ToList();

        StatementGrid.ItemsSource = rows;
        var outstanding = _payments.TotalOutstanding(_customerId);
        var lifetimePaise = _payments.Statement(_customerId).Sum(row => row.DebitPaise);
        var lifetimePaid = _payments.Statement(_customerId).Sum(row => row.CreditPaise);
        SummaryText.Text =
            $"Bills ₹{Amount.Format(lifetimePaise)}  ·  Received ₹{Amount.Format(lifetimePaid)}  ·  {rows.Count} entries shown";
        OutstandingText.Text = $"Balance now: ₹{Amount.Format(outstanding)}";
    }

    private void OnDateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) Load();
    }

    private void OnRemind(object sender, RoutedEventArgs e)
    {
        var outstanding = _payments.TotalOutstanding(_customerId);
        if (outstanding <= 0)
        {
            MessageText.Text = $"{_customerName} has nothing pending.";
            return;
        }

        var message = $"Namaskar {_customerName}, your pending payment at {_session.Profile.ShopName} is " +
                      $"₹{Amount.Format(outstanding)}. Please contact us regarding the payment. Thank you.";
        UdhaarView.OpenWhatsApp(_mobile, message);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

public sealed class StatementLine
{
    public StatementLine(StatementRow row)
    {
        DateText = row.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        Description = row.Description;
        DebitText = row.DebitPaise == 0 ? "-" : Amount.Format(row.DebitPaise);
        CreditText = row.CreditPaise == 0 ? "-" : Amount.Format(row.CreditPaise);
        BalanceText = Amount.Format(row.BalancePaise);
    }

    public string DateText { get; }
    public string Description { get; }
    public string DebitText { get; }
    public string CreditText { get; }
    public string BalanceText { get; }
}
