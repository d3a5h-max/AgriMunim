using AgriMunim.Core.Gst;
using AgriMunim.Core.Money;

namespace AgriMunim.Core.Billing;

/// <summary>What the biller types for one line: rate, quantity, discount and the product's GST rate.</summary>
public readonly record struct DraftLine(long RatePaise, decimal Quantity, long DiscountPaise, decimal GstRatePercent);

public readonly record struct LineTotals(
    long GrossPaise,
    long DiscountPaise,
    long TaxablePaise,
    long CgstPaise,
    long SgstPaise,
    long IgstPaise,
    long TotalPaise)
{
    public long TaxPaise => CgstPaise + SgstPaise + IgstPaise;
}

public readonly record struct InvoiceTotals(
    long SubTotalPaise,
    long DiscountPaise,
    long TaxablePaise,
    long CgstPaise,
    long SgstPaise,
    long IgstPaise,
    long TaxPaise,
    long RoundOffPaise,
    long GrandTotalPaise);

public static class InvoiceCalculator
{
    /// <summary>
    /// One invoice line. The discount can never exceed the gross amount, and the tax is computed
    /// on the discounted taxable value so line totals always agree with the invoice total.
    /// </summary>
    public static LineTotals Line(DraftLine draft, bool interState, bool taxApplicable)
    {
        if (draft.RatePaise < 0) throw new ArgumentOutOfRangeException(nameof(draft));
        if (draft.Quantity <= 0) throw new ArgumentOutOfRangeException(nameof(draft), "Quantity must be more than zero.");
        if (draft.DiscountPaise < 0) throw new ArgumentOutOfRangeException(nameof(draft));

        var gross = Round(draft.RatePaise * draft.Quantity);
        var discount = Math.Min(draft.DiscountPaise, gross);
        var taxable = gross - discount;

        if (!taxApplicable || draft.GstRatePercent == 0)
            return new LineTotals(gross, discount, taxable, 0, 0, 0, taxable);

        var tax = GstCalculator.OnTaxableAmount(taxable, draft.GstRatePercent, interState);
        return new LineTotals(gross, discount, taxable, tax.CgstPaise, tax.SgstPaise, tax.IgstPaise, taxable + tax.TotalTaxPaise);
    }

    /// <summary>Fixed-rupee discount for a line, as the biller may enter either kind.</summary>
    public static long PercentDiscount(long grossPaise, decimal percent)
    {
        if (percent < 0 || percent > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        return Round(grossPaise * percent / 100m);
    }

    /// <summary>
    /// Invoice totals with a rupee round-off, so the grand total is what the customer actually pays
    /// and the round-off is printed as its own line instead of hiding in a tax figure.
    /// </summary>
    public static InvoiceTotals Total(IEnumerable<LineTotals> lines)
    {
        long subTotal = 0, discount = 0, taxable = 0, cgst = 0, sgst = 0, igst = 0;

        foreach (var line in lines)
        {
            subTotal += line.GrossPaise;
            discount += line.DiscountPaise;
            taxable += line.TaxablePaise;
            cgst += line.CgstPaise;
            sgst += line.SgstPaise;
            igst += line.IgstPaise;
        }

        var tax = cgst + sgst + igst;
        var raw = taxable + tax;
        var grand = Amount.RoundToRupee(raw);

        return new InvoiceTotals(subTotal, discount, taxable, cgst, sgst, igst, tax, grand - raw, grand);
    }

    private static long Round(decimal value) => (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);
}
