using AgriMunim.Core.Gst;
using Xunit;

namespace AgriMunim.Tests;

public class GstCalculatorTests
{
    [Fact]
    public void IntraState_tax_splits_evenly_between_cgst_and_sgst()
    {
        var line = GstCalculator.OnTaxableAmount(10_000, 18m, interState: false);

        Assert.Equal(1_800, line.TotalTaxPaise);
        Assert.Equal(900, line.CgstPaise);
        Assert.Equal(900, line.SgstPaise);
        Assert.Equal(0, line.IgstPaise);
        Assert.Equal(11_800, line.TotalPaise);
    }

    [Fact]
    public void InterState_tax_is_all_igst()
    {
        var line = GstCalculator.OnTaxableAmount(10_000, 18m, interState: true);

        Assert.Equal(1_800, line.IgstPaise);
        Assert.Equal(0, line.CgstPaise);
        Assert.Equal(0, line.SgstPaise);
        Assert.Equal(11_800, line.TotalPaise);
    }

    [Fact]
    public void Odd_paise_tax_still_adds_up_to_the_total()
    {
        var line = GstCalculator.OnTaxableAmount(333, 18m, interState: false);

        Assert.Equal(60, line.TotalTaxPaise);
        Assert.Equal(30, line.CgstPaise);
        Assert.Equal(30, line.SgstPaise);
        Assert.Equal(393, line.TotalPaise);
    }

    [Theory]
    [InlineData(100, 18, 18)]
    [InlineData(1, 18, 0)]
    [InlineData(9_999, 12, 1_200)]
    [InlineData(50, 0, 0)]
    public void Tax_rounds_half_away_from_zero_at_paise(long taxable, int rate, long expectedTax)
    {
        var line = GstCalculator.OnTaxableAmount(taxable, rate, interState: true);

        Assert.Equal(expectedTax, line.TotalTaxPaise);
    }

    [Fact]
    public void Inclusive_price_keeps_the_customer_total_unchanged()
    {
        var line = GstCalculator.OnInclusiveAmount(11_800, 18m, interState: false);

        Assert.Equal(10_000, line.TaxablePaise);
        Assert.Equal(1_800, line.TotalTaxPaise);
        Assert.Equal(11_800, line.TotalPaise);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(999)]
    [InlineData(1_234_567)]
    public void Inclusive_taxable_plus_tax_always_equals_the_shop_price(long mrp)
    {
        foreach (var rate in GstRates.GoodsSlabs)
        {
            var line = GstCalculator.OnInclusiveAmount(mrp, rate, interState: false);
            Assert.Equal(mrp, line.TaxablePaise + line.TotalTaxPaise);
            Assert.Equal(mrp, line.TotalPaise);
        }
    }

    [Fact]
    public void Cgst_plus_sgst_always_equals_total_tax()
    {
        for (var paise = 0; paise < 500; paise++)
        {
            var line = GstCalculator.OnTaxableAmount(paise, 18m, interState: false);
            Assert.Equal(line.TotalTaxPaise, line.CgstPaise + line.SgstPaise);
        }
    }

    [Fact]
    public void Negative_amount_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GstCalculator.OnTaxableAmount(-1, 18m, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => GstCalculator.OnInclusiveAmount(-1, 18m, false));
    }

    [Fact]
    public void Goods_slabs_match_the_gst_rate_list()
    {
        Assert.Contains(18m, GstRates.GoodsSlabs);
        Assert.DoesNotContain(7m, GstRates.GoodsSlabs);
        Assert.False(GstRates.IsGoodsSlab(7m));
        Assert.True(GstRates.IsGoodsSlab(0.25m));
    }
}
