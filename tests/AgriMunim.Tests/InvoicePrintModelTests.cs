using AgriMunim.Core.Billing;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using Xunit;

namespace AgriMunim.Tests;

public class AmountInWordsTests
{
    [Theory]
    [InlineData(0, "Zero Rupees Only")]
    [InlineData(100, "One Rupee Only")]
    [InlineData(150, "One Rupee and Fifty Paise Only")]
    [InlineData(12_505, "One Hundred Twenty Five Rupees and Five Paise Only")]
    [InlineData(1_000_00, "One Thousand Rupees Only")]
    [InlineData(1_23_45_678, "One Lakh Twenty Three Thousand Four Hundred Fifty Six Rupees and Seventy Eight Paise Only")]
    [InlineData(12_34_56_789, "Twelve Lakh Thirty Four Thousand Five Hundred Sixty Seven Rupees and Eighty Nine Paise Only")]
    public void Indian_numbering(long paise, string expected)
    {
        Assert.Equal(expected, AmountInWords.Format(paise));
    }

    [Fact]
    public void Crore_group_is_used_beyond_one_crore()
    {
        Assert.Equal("One Crore Rupees Only", AmountInWords.Format(1_00_00_000_00));
    }
}

public class InvoicePrintModelTests
{
    private static BusinessProfile Profile() => new()
    {
        ShopName = "Shree Agri Seva",
        AddressLine1 = "Main Road",
        City = "Pune",
        PinCode = "411001",
        MobileNumber = "9876543210",
        Gstin = "27ABCDE1234F1Z5",
        GstRegistrationType = GstRegistrationType.Regular,
        InvoiceLanguage = AppLanguage.Marathi,
        PaperSize = "80mm"
    };

    private static Invoice Invoice() => new()
    {
        Number = "INV/2026-27/0007",
        InvoiceDate = new DateOnly(2026, 11, 29),
        CustomerName = "Ramesh Patil",
        PaymentMode = PaymentMode.Udhaar,
        TaxablePaise = 100_000,
        CgstPaise = 9_000,
        SgstPaise = 9_000,
        GrandTotalPaise = 1_18_000,
        PaidPaise = 18_000,
        Lines =
        {
            new InvoiceLine
            {
                Description = "Urea 45kg",
                BatchNumber = "B-11",
                Quantity = 2,
                Unit = MeasurementUnit.Bag,
                RatePaise = 25_000,
                GstRatePercent = 18,
                TaxablePaise = 100_000,
                CgstPaise = 9_000,
                SgstPaise = 9_000
            }
        }
    };

    [Fact]
    public void Labels_follow_the_document_language()
    {
        var model = InvoicePrintModel.From(Invoice(), Profile(), null, AppLanguage.Marathi);

        Assert.Equal("कर बीजक", model.Title);
        Assert.Equal("बिल क्र.", model.Meta[0].Label);
        Assert.Equal("Ramesh Patil", model.CustomerName);
        Assert.Contains(model.Totals, row => row.Label == "एकूण रक्कम");
    }

    [Fact]
    public void Walk_in_customer_uses_the_localised_label()
    {
        var invoice = Invoice();
        invoice.CustomerName = string.Empty;

        var model = InvoicePrintModel.From(invoice, Profile(), null, AppLanguage.Marathi);

        Assert.Equal("रोख ग्राहक", model.CustomerName);
    }

    [Fact]
    public void Paper_override_wins_over_the_profile()
    {
        var model = InvoicePrintModel.From(Invoice(), Profile(), null, AppLanguage.English, InvoicePaper.Thermal58);

        Assert.Equal(InvoicePaper.Thermal58, model.Paper);
    }

    [Fact]
    public void Totals_include_tax_paid_and_balance()
    {
        var model = InvoicePrintModel.From(Invoice(), Profile(), null, AppLanguage.English);

        Assert.Contains(model.Totals, row => row.Label == "CGST" && row.Value == "90.00");
        Assert.Contains(model.Totals, row => row.Label == "Grand total" && row.Value == "1,180.00");
        Assert.Contains(model.Totals, row => row.Label == "Balance (Udhaar)" && row.Value == "1,000.00");
        Assert.StartsWith("One Thousand One Hundred Eighty Rupees", model.AmountInWordsText);
    }

    [Fact]
    public void Unregistered_shop_prints_a_plain_invoice()
    {
        var profile = Profile();
        profile.GstRegistrationType = GstRegistrationType.Unregistered;

        var model = InvoicePrintModel.From(Invoice(), profile, null, AppLanguage.English);

        Assert.Equal("Invoice", model.Title);
    }

    [Fact]
    public void Cancelled_invoice_carries_the_reason()
    {
        var invoice = Invoice();
        invoice.Status = InvoiceStatus.Cancelled;
        invoice.CancelReason = "Billed twice";

        var model = InvoicePrintModel.From(invoice, Profile(), null, AppLanguage.English);

        Assert.Equal("CANCELLED — Billed twice", model.CancelledNotice);
    }
}
