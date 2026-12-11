using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class UdhaarView : UserControl
{
    private readonly AppSession _session;
    private readonly PaymentRepository _payments;
    private List<UdhaarRow> _rows = new();

    public UdhaarView(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _payments = new PaymentRepository(session.Database);

        Heading.Text = "Udhaar";
        PaymentButton.Content = "Record payment";
        StatementButton.Content = "Statement";
        RemindButton.Content = "Remind on WhatsApp";
        SearchBox.Tag = "Search customer or mobile";

        Refresh();
    }

    private UdhaarFilter Filter => FilterCombo.SelectedIndex switch
    {
        1 => UdhaarFilter.Outstanding,
        2 => UdhaarFilter.Overdue,
        3 => UdhaarFilter.RecentlyPaid,
        _ => UdhaarFilter.All
    };

    private void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var overview = _payments.Overview(today);
        OutstandingValue.Text = Amount.Format(overview.OutstandingPaise);
        OverdueValue.Text = Amount.Format(overview.OverduePaise);
        CollectedValue.Text = Amount.Format(overview.CollectedTodayPaise);
        CustomersValue.Text = overview.CustomerCount.ToString(CultureInfo.InvariantCulture);

        var term = SearchBox.Text.Trim();
        _rows = _payments.Customers(Filter, today)
            .Where(row => term.Length == 0
                          || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                          || row.Mobile.Contains(term, StringComparison.OrdinalIgnoreCase))
            .Select(row => new UdhaarRow(row))
            .ToList();

        UdhaarGrid.ItemsSource = _rows;
        EmptyText.Text = _rows.Count == 0
            ? "No customers to show here yet."
            : string.Empty;
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) Refresh();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) Refresh();
    }

    private void OnRecordPayment(object sender, RoutedEventArgs e)
    {
        if (UdhaarGrid.SelectedItem is not UdhaarRow row)
        {
            MessageBox.Show("Choose a customer first.", "Record payment");
            return;
        }

        if (row.OutstandingPaise <= 0)
        {
            MessageBox.Show($"{row.Name} has no outstanding balance.", "Record payment");
            return;
        }

        var dialog = new PaymentDialog(_session, row.CustomerId, row.Name) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;

        MessageBox.Show($"Receipt {dialog.Result?.ReceiptNumber} recorded.", "Repayment saved");
        Refresh();
    }

    private void OnStatement(object sender, RoutedEventArgs e)
    {
        if (UdhaarGrid.SelectedItem is not UdhaarRow row) return;

        var dialog = new StatementDialog(_session, row.CustomerId, row.Name, row.Mobile) { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
        Refresh();
    }

    private void OnRemind(object sender, RoutedEventArgs e)
    {
        if (UdhaarGrid.SelectedItem is not UdhaarRow row) return;

        if (row.OutstandingPaise <= 0)
        {
            MessageBox.Show($"{row.Name} has nothing pending.", "Reminder");
            return;
        }

        var message = BuildReminder(row.Name, row.OutstandingPaise);
        var choice = MessageBox.Show(
            $"Send this reminder on WhatsApp?\n\n{message}\n\nWhatsApp opens with the message ready; you send it yourself.",
            "Udhaar reminder",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Information);

        if (choice != MessageBoxResult.OK) return;
        OpenWhatsApp(row.Mobile, message);
    }

    private string BuildReminder(string name, long outstandingPaise)
    {
        var shop = _session.Profile.ShopName;
        return $"Namaskar {name}, your pending payment at {shop} is ₹{Amount.Format(outstandingPaise)}. " +
               "Please contact us regarding the payment. Thank you.";
    }

    internal static void OpenWhatsApp(string mobile, string message)
    {
        var digits = new string(mobile.Where(char.IsDigit).ToArray());
        if (digits.Length == 10) digits = "91" + digits;
        if (digits.Length < 10)
        {
            MessageBox.Show("This customer has no usable mobile number.", "WhatsApp");
            return;
        }

        var url = $"https://wa.me/{digits}?text={Uri.EscapeDataString(message)}";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e) => OnRecordPayment(sender, e);
}

public sealed class UdhaarRow
{
    public UdhaarRow(UdhaarCustomerRow row)
    {
        CustomerId = row.CustomerId;
        Name = row.Name;
        Mobile = row.Mobile;
        OutstandingPaise = row.OutstandingPaise;
        OutstandingText = Amount.Format(row.OutstandingPaise);
        OldestDueText = row.OldestDueDate?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "-";
        LastPaymentText = row.LastPaymentDate?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "-";

        var oldest = row.OldestDueDate ?? DateOnly.FromDateTime(DateTime.Today);
        var days = DateOnly.FromDateTime(DateTime.Today).DayNumber - oldest.DayNumber;
        StatusText = row.OutstandingPaise <= 0
            ? "Settled"
            : row.IsOverdue ? $"Overdue {days} d" : "In credit";
    }

    public long CustomerId { get; }
    public string Name { get; }
    public string Mobile { get; }
    public long OutstandingPaise { get; }
    public string OutstandingText { get; }
    public string OldestDueText { get; }
    public string LastPaymentText { get; }
    public string StatusText { get; }
}
