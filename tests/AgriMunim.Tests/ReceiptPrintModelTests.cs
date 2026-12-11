using AgriMunim.Core.Billing;
using AgriMunim.Core.Domain;
using Xunit;

namespace AgriMunim.Tests;

public class ReceiptPrintModelTests
{
    [Fact]
    public void Receipt_carries_number_mode_allocations_and_balance()
    {
        var payment = new Payment
        {
            ReceiptNumber = "RCPT/2026-27/0003",
            Date = new DateOnly(2026, 11, 29),
            AmountPaise = 50_000,
            Mode = CollectionMode.Upi
        };
        var profile = new BusinessProfile
        {
            ShopName = "Shree Agri Seva",
            AddressLine1 = "Main Road",
            City = "Pune",
            PinCode = "411001",
            Gstin = "27ABCDE1234F1Z5",
            PaperSize = "58mm"
        };

        var model = ReceiptPrintModel.FromPayment(
            payment, profile, "Ramesh Patil",
            new[] { new ReceiptAllocation("INV/2026-27/0007", "500.00") },
            remainingBalancePaise: 1_000_00,
            AppLanguage.English);

        Assert.Equal("Payment Receipt", model.Title);
        Assert.Equal(InvoicePaper.Thermal58, model.Paper);
        Assert.Contains(model.Fields, field => field.Label == "Receipt No." && field.Value == "RCPT/2026-27/0003");
        Assert.Contains(model.Fields, field => field.Label == "Mode" && field.Value == "UPI");
        Assert.Contains(model.Fields, field => field.Label == "Remaining balance" && field.Value == "1,000.00");
        Assert.Single(model.Allocations);
        Assert.Equal("Five Hundred Rupees Only", model.AmountInWordsText);
    }
}
