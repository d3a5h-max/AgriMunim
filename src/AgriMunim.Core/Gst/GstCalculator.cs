namespace AgriMunim.Core.Gst;

public static class GstRates
{
    /// <summary>GST slabs in force for goods; 0 is exempt.</summary>
    public static readonly IReadOnlyList<decimal> GoodsSlabs = new[] { 0m, 0.25m, 3m, 5m, 12m, 18m, 28m };

    public static bool IsGoodsSlab(decimal ratePercent) => GoodsSlabs.Contains(ratePercent);
}

/// <summary>
/// Result of taxing one invoice line. Amounts are paise so CGST + SGST always equals the tax charged.
/// </summary>
public readonly record struct TaxBreakup(
    long TaxablePaise,
    long CgstPaise,
    long SgstPaise,
    long IgstPaise,
    long TotalPaise,
    decimal RatePercent)
{
    public long TotalTaxPaise => CgstPaise + SgstPaise + IgstPaise;
}

public static class GstCalculator
{
    /// <summary>Tax on a price that excludes GST.</summary>
    public static TaxBreakup OnTaxableAmount(long taxablePaise, decimal ratePercent, bool interState)
    {
        if (taxablePaise < 0) throw new ArgumentOutOfRangeException(nameof(taxablePaise));
        if (ratePercent < 0) throw new ArgumentOutOfRangeException(nameof(ratePercent));

        var tax = RoundPaise(taxablePaise * ratePercent / 100m);
        return Split(taxablePaise, tax, ratePercent, interState);
    }

    /// <summary>
    /// Tax already contained in a shop price (MRP). The taxable value is backed out of the total,
    /// so the tax never makes the line total drift from what the customer pays.
    /// </summary>
    public static TaxBreakup OnInclusiveAmount(long grossPaise, decimal ratePercent, bool interState)
    {
        if (grossPaise < 0) throw new ArgumentOutOfRangeException(nameof(grossPaise));
        if (ratePercent < 0) throw new ArgumentOutOfRangeException(nameof(ratePercent));

        var taxable = RoundPaise(grossPaise * 100m / (100m + ratePercent));
        var tax = grossPaise - taxable;
        return Split(taxable, tax, ratePercent, interState);
    }

    private static TaxBreakup Split(long taxable, long tax, decimal ratePercent, bool interState)
    {
        if (interState)
            return new TaxBreakup(taxable, 0, 0, tax, taxable + tax, ratePercent);

        var cgst = RoundPaise(tax / 2m);
        var sgst = tax - cgst;
        return new TaxBreakup(taxable, cgst, sgst, 0, taxable + tax, ratePercent);
    }

    private static long RoundPaise(decimal value) =>
        (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);
}
