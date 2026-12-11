using AgriMunim.Core.Domain;
using AgriMunim.Core.Gst;

namespace AgriMunim.Core.Purchases;

/// <summary>One purchase line as the owner types it. Rate and totals are paise, excluding GST.</summary>
public readonly record struct PurchaseDraftLine(
    long ProductId,
    string ProductName,
    decimal QuantityOrdered,
    decimal QuantityReceived,
    string BatchNumber,
    DateOnly? ExpiryDate,
    long RatePaise,
    decimal GstRatePercent);

public readonly record struct PurchaseLineTotals(
    long GrossPaise,
    long TaxablePaise,
    long CgstPaise,
    long SgstPaise,
    long IgstPaise,
    long TotalPaise)
{
    public long TaxPaise => CgstPaise + SgstPaise + IgstPaise;
}

public readonly record struct PurchaseTotals(
    long SubTotalPaise,
    long TaxablePaise,
    long CgstPaise,
    long SgstPaise,
    long IgstPaise,
    long TaxPaise,
    long RoundOffPaise,
    long GrandTotalPaise);

public static class PurchaseCalculator
{
    /// <summary>Input GST on a purchase line, split the same way the sale invoice splits output tax.</summary>
    public static PurchaseLineTotals Line(PurchaseDraftLine draft, bool interState, bool taxApplicable)
    {
        if (draft.RatePaise < 0) throw new ArgumentOutOfRangeException(nameof(draft));
        if (draft.QuantityReceived < 0) throw new ArgumentOutOfRangeException(nameof(draft), "Received quantity cannot be negative.");
        if (draft.QuantityReceived == 0)
            return new PurchaseLineTotals(0, 0, 0, 0, 0, 0);

        var gross = (long)Math.Round(draft.RatePaise * draft.QuantityReceived, MidpointRounding.AwayFromZero);

        if (!taxApplicable || draft.GstRatePercent == 0)
            return new PurchaseLineTotals(gross, gross, 0, 0, 0, gross);

        var tax = GstCalculator.OnTaxableAmount(gross, draft.GstRatePercent, interState);
        return new PurchaseLineTotals(gross, gross, tax.CgstPaise, tax.SgstPaise, tax.IgstPaise, gross + tax.TotalTaxPaise);
    }

    /// <summary>Purchase totals with the same rupee round-off rule as billing, so cash paid is a whole rupee.</summary>
    public static PurchaseTotals Total(IEnumerable<PurchaseLineTotals> lines)
    {
        long subTotal = 0, taxable = 0, cgst = 0, sgst = 0, igst = 0;
        foreach (var line in lines)
        {
            subTotal += line.GrossPaise;
            taxable += line.TaxablePaise;
            cgst += line.CgstPaise;
            sgst += line.SgstPaise;
            igst += line.IgstPaise;
        }

        var tax = cgst + sgst + igst;
        var beforeRound = taxable + tax;
        var rupees = (long)Math.Round(beforeRound / 100m, MidpointRounding.AwayFromZero);
        var grand = rupees * 100;

        return new PurchaseTotals(subTotal, taxable, cgst, sgst, igst, tax, grand - beforeRound, grand);
    }

    /// <summary>Quantities in one unit, e.g. "3 x 45 kg" is not converted: the unit is the product's own.</summary>
    public static decimal Pending(decimal ordered, decimal received) => Math.Max(0, ordered - received);

    public static string Label(PurchaseStatus status) => status switch
    {
        PurchaseStatus.Cancelled => "Cancelled",
        _ => "Active"
    };

    public static string Label(PurchaseOrderStatus status) => status switch
    {
        PurchaseOrderStatus.Received => "Received",
        PurchaseOrderStatus.Closed => "Closed",
        PurchaseOrderStatus.Cancelled => "Cancelled",
        _ => "Open"
    };
}
