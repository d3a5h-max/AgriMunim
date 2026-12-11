using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;

namespace AgriMunim.Desktop.Views;

/// <summary>Several methods for one counter payment (Business Rules §7.1-7.3).</summary>
public partial class SplitPaymentDialog : Window
{
    private readonly long _totalPaise;

    public SplitPaymentDialog(long totalPaise, IReadOnlyList<BillPayment> existing)
    {
        InitializeComponent();
        _totalPaise = totalPaise;

        CancelButton.Content = "Cancel";
        SaveButton.Content = "Use split";
        SummaryText.Text = $"Bill total ₹{Amount.Format(totalPaise)}. The amounts must add up to the amount received.";

        foreach (var payment in existing)
        {
            var box = payment.Mode switch
            {
                CollectionMode.Upi => UpiBox,
                CollectionMode.BankTransfer => BankBox,
                CollectionMode.Card => CardBox,
                _ => CashBox
            };
            box.Text = Amount.FromPaise(payment.AmountPaise).ToString("0.00", CultureInfo.InvariantCulture);
        }
    }

    public IReadOnlyList<BillPayment> Result { get; private set; } = Array.Empty<BillPayment>();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        MessageText.Text = string.Empty;
        var payments = new List<BillPayment>();

        var entries = new (TextBox Box, CollectionMode Mode, string Label)[]
        {
            (CashBox, CollectionMode.Cash, "cash"),
            (UpiBox, CollectionMode.Upi, "UPI"),
            (BankBox, CollectionMode.BankTransfer, "bank"),
            (CardBox, CollectionMode.Card, "card")
        };

        foreach (var entry in entries)
        {
            var text = entry.Box.Text.Trim().Replace(",", string.Empty);
            if (text.Length == 0) continue;
            if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var rupees) || rupees < 0)
            {
                MessageText.Text = $"The {entry.Label} amount is not a rupee amount, like 250.00.";
                return;
            }

            var paise = Amount.ToPaise(rupees);
            if (paise > 0) payments.Add(new BillPayment(entry.Mode, paise));
        }

        if (payments.Count == 0)
        {
            MessageText.Text = "Enter at least one amount.";
            return;
        }

        var sum = payments.Sum(payment => payment.AmountPaise);
        if (sum > _totalPaise)
        {
            MessageText.Text = $"The split adds up to ₹{Amount.Format(sum)}, more than the bill total of ₹{Amount.Format(_totalPaise)}.";
            return;
        }

        Result = payments;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
