using AgriMunim.Core.Billing;
using Xunit;

namespace AgriMunim.Tests;

public class InvoiceCalculatorTests
{
    [Fact]
    public void Line_tax_is_charged_on_the_discounted_value()
    {
        var line = InvoiceCalculator.Line(new DraftLine(10_000, 2, 500, 18m), interState: false, taxApplicable: true);

        Assert.Equal(20_000, line.GrossPaise);
        Assert.Equal(500, line.DiscountPaise);
        Assert.Equal(19_500, line.TaxablePaise);
        Assert.Equal(3_510, line.TaxPaise);
        Assert.Equal(1_755, line.CgstPaise);
        Assert.Equal(1_755, line.SgstPaise);
        Assert.Equal(23_010, line.TotalPaise);
    }

    [Fact]
    public void Inter_state_line_is_all_igst()
    {
        var line = InvoiceCalculator.Line(new DraftLine(10_000, 1, 0, 12m), interState: true, taxApplicable: true);

        Assert.Equal(1_200, line.IgstPaise);
        Assert.Equal(0, line.CgstPaise);
        Assert.Equal(0, line.SgstPaise);
        Assert.Equal(11_200, line.TotalPaise);
    }

    [Fact]
    public void Composition_scheme_charges_no_tax()
    {
        var line = InvoiceCalculator.Line(new DraftLine(10_000, 3, 0, 18m), interState: false, taxApplicable: false);

        Assert.Equal(0, line.TaxPaise);
        Assert.Equal(30_000, line.TotalPaise);
    }

    [Fact]
    public void Discount_is_capped_at_the_gross_amount()
    {
        var line = InvoiceCalculator.Line(new DraftLine(1_000, 1, 5_000, 5m), interState: false, taxApplicable: true);

        Assert.Equal(1_000, line.DiscountPaise);
        Assert.Equal(0, line.TaxablePaise);
        Assert.Equal(0, line.TotalPaise);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_quantity_is_refused(int quantity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            InvoiceCalculator.Line(new DraftLine(100, quantity, 0, 18m), false, true));
    }

    [Fact]
    public void Negative_rate_or_discount_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InvoiceCalculator.Line(new DraftLine(-1, 1, 0, 18m), false, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => InvoiceCalculator.Line(new DraftLine(100, 1, -1, 18m), false, true));
    }

    [Theory]
    [InlineData(20_000, 5, 1_000)]
    [InlineData(19_999, 2.5, 500)]
    [InlineData(100, 0, 0)]
    public void Percent_discount_rounds_to_the_paise(long gross, double percent, long expected)
    {
        Assert.Equal(expected, InvoiceCalculator.PercentDiscount(gross, (decimal)percent));
    }

    [Fact]
    public void Percent_discount_outside_zero_to_hundred_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InvoiceCalculator.PercentDiscount(100, 101));
        Assert.Throws<ArgumentOutOfRangeException>(() => InvoiceCalculator.PercentDiscount(100, -1));
    }

    [Fact]
    public void Invoice_total_sums_lines_and_rounds_to_the_rupee()
    {
        var lineOne = InvoiceCalculator.Line(new DraftLine(10_000, 1, 0, 18m), false, true);
        var lineTwo = InvoiceCalculator.Line(new DraftLine(9_999, 1, 0, 12m), false, true);

        var totals = InvoiceCalculator.Total(new[] { lineOne, lineTwo });

        Assert.Equal(19_999, totals.SubTotalPaise);
        Assert.Equal(19_999, totals.TaxablePaise);
        Assert.Equal(3_000, totals.TaxPaise);
        Assert.Equal(22_999, totals.TaxablePaise + totals.TaxPaise);
        Assert.Equal(1, totals.RoundOffPaise);
        Assert.Equal(23_000, totals.GrandTotalPaise);
    }

    [Fact]
    public void Grand_total_is_always_line_totals_plus_round_off()
    {
        for (var paise = 0; paise < 300; paise += 13)
        {
            var line = InvoiceCalculator.Line(new DraftLine(paise, 1, 0, 18m), false, true);
            var totals = InvoiceCalculator.Total(new[] { line });

            Assert.Equal(totals.GrandTotalPaise, line.TotalPaise + totals.RoundOffPaise);
            Assert.True(Math.Abs(totals.RoundOffPaise) <= 50);
        }
    }

    [Fact]
    public void Empty_invoice_totals_to_zero()
    {
        var totals = InvoiceCalculator.Total(Array.Empty<LineTotals>());

        Assert.Equal(0, totals.GrandTotalPaise);
        Assert.Equal(0, totals.RoundOffPaise);
    }
}

public class InvoiceNumberingTests
{
    [Theory]
    [InlineData("SAA", "2026-27", 1, "SAA/2026-27/0001")]
    [InlineData("inv", "2026-27", 42, "INV/2026-27/0042")]
    [InlineData("", "2026-27", 7, "INV/2026-27/0007")]
    [InlineData("  sa ", "2027-28", 12345, "SA/2027-28/12345")]
    public void Numbers_are_prefix_year_and_serial(string prefix, string year, int serial, string expected)
    {
        Assert.Equal(expected, InvoiceNumbering.Format(prefix, year, serial));
    }

    [Fact]
    public void Blank_prefix_falls_back_to_inv()
    {
        Assert.Equal("INV", InvoiceNumbering.NormalisePrefix("   "));
        Assert.Equal("INV", InvoiceNumbering.NormalisePrefix(null));
    }
}
