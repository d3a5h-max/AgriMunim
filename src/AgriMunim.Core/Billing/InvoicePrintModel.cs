using System.Globalization;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Localization;
using AgriMunim.Core.Money;
using MoneyAmount = AgriMunim.Core.Money.AmountInWords;

namespace AgriMunim.Core.Billing;

public enum InvoicePaper
{
    A4 = 1,
    A5 = 2,
    Thermal80 = 3,
    Thermal58 = 4
}

public static class InvoicePapers
{
    public static InvoicePaper Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "a5" => InvoicePaper.A5,
        "80mm" or "80 mm" => InvoicePaper.Thermal80,
        "58mm" or "58 mm" => InvoicePaper.Thermal58,
        _ => InvoicePaper.A4
    };

    public static string Label(InvoicePaper paper) => paper switch
    {
        InvoicePaper.A5 => "A5",
        InvoicePaper.Thermal80 => "80mm",
        InvoicePaper.Thermal58 => "58mm",
        _ => "A4"
    };

    public static bool IsThermal(InvoicePaper paper) =>
        paper is InvoicePaper.Thermal58 or InvoicePaper.Thermal80;
}

public sealed record InvoicePrintField(string Label, string Value);

public sealed record InvoicePrintLine(
    string Description,
    string Batch,
    string Quantity,
    string Rate,
    string Discount,
    string Gst,
    string Amount);

/// <summary>
/// A language-resolved snapshot of what an invoice looks like on paper. Screen, printer and PDF all
/// read this, so a bill cannot look different in each place.
/// </summary>
public sealed record InvoicePrintModel(
    string Title,
    InvoicePaper Paper,
    string ShopName,
    IReadOnlyList<string> ShopDetails,
    IReadOnlyList<InvoicePrintField> Meta,
    string CustomerHeading,
    string CustomerName,
    IReadOnlyList<string> CustomerDetails,
    IReadOnlyList<string> ItemHeaders,
    IReadOnlyList<InvoicePrintLine> Lines,
    IReadOnlyList<InvoicePrintField> Totals,
    string AmountInWordsLabel,
    string AmountInWordsText,
    string FooterNote,
    string? CancelledNotice)
{
    public static InvoicePrintModel From(
        Invoice invoice,
        BusinessProfile profile,
        Customer? customer,
        AppLanguage language,
        InvoicePaper? paper = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(profile);

        var t = (string key) => AppStrings.T(language, key);
        var chosenPaper = paper ?? InvoicePapers.Parse(profile.PaperSize);

        var shopDetails = new List<string>();
        var address = string.Join(", ", new[]
        {
            profile.AddressLine1,
            profile.AddressLine2,
            string.IsNullOrWhiteSpace(profile.PinCode) ? profile.City : $"{profile.City} - {profile.PinCode}"
        }.Where(part => !string.IsNullOrWhiteSpace(part)));
        if (address.Length > 0) shopDetails.Add(address);
        if (!string.IsNullOrWhiteSpace(profile.MobileNumber))
            shopDetails.Add($"{t("invoice.mobile")}: {profile.MobileNumber}");
        if (!string.IsNullOrWhiteSpace(profile.Gstin))
            shopDetails.Add($"{profile.Gstin}");

        var meta = new List<InvoicePrintField>
        {
            new(t("invoice.no"), invoice.Number),
            new(t("invoice.date"), invoice.InvoiceDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)),
            new(t("invoice.payment"), ModeLabel(t, invoice.PaymentMode))
        };

        var customerDetails = new List<string>();
        if (customer is not null)
        {
            if (!string.IsNullOrWhiteSpace(customer.Mobile)) customerDetails.Add(customer.Mobile);
            if (!string.IsNullOrWhiteSpace(customer.Village)) customerDetails.Add(customer.Village);
        }

        var lines = invoice.Lines.Select(line => new InvoicePrintLine(
            line.Description,
            line.BatchNumber,
            $"{Trim(line.Quantity)} {Units.Label(line.Unit)}",
            MoneyAmount.Rupees(line.RatePaise),
            MoneyAmount.Rupees(line.DiscountPaise),
            $"{Trim(line.GstRatePercent)}%",
            MoneyAmount.Rupees(line.LineTotalPaise))).ToList();

        var totals = new List<InvoicePrintField>
        {
            new(t("invoice.taxable"), MoneyAmount.Rupees(invoice.TaxablePaise))
        };
        if (invoice.DiscountPaise > 0)
            totals.Add(new(t("invoice.disc"), MoneyAmount.Rupees(invoice.DiscountPaise)));
        if (invoice.CgstPaise > 0) totals.Add(new(t("invoice.cgst"), MoneyAmount.Rupees(invoice.CgstPaise)));
        if (invoice.SgstPaise > 0) totals.Add(new(t("invoice.sgst"), MoneyAmount.Rupees(invoice.SgstPaise)));
        if (invoice.IgstPaise > 0) totals.Add(new(t("invoice.igst"), MoneyAmount.Rupees(invoice.IgstPaise)));
        if (invoice.RoundOffPaise != 0)
            totals.Add(new(t("invoice.roundOff"), MoneyAmount.Rupees(invoice.RoundOffPaise)));
        totals.Add(new(t("invoice.total"), MoneyAmount.Rupees(invoice.GrandTotalPaise)));
        totals.Add(new(t("invoice.paid"), MoneyAmount.Rupees(invoice.PaidPaise)));
        if (invoice.BalancePaise > 0)
            totals.Add(new(t("invoice.balance"), MoneyAmount.Rupees(invoice.BalancePaise)));

        var title = profile.GstRegistrationType switch
        {
            GstRegistrationType.Regular => t("invoice.title"),
            GstRegistrationType.Composition => t("invoice.billOfSupply"),
            _ => t("invoice.nonGst")
        };

        return new InvoicePrintModel(
            title,
            chosenPaper,
            profile.ShopName,
            shopDetails,
            meta,
            t("invoice.customer"),
            string.IsNullOrWhiteSpace(invoice.CustomerName) ? t("invoice.walkIn") : invoice.CustomerName,
            customerDetails,
            new[]
            {
                t("invoice.item"), t("invoice.batch"), t("invoice.qty"),
                t("invoice.rate"), t("invoice.gst"), t("invoice.amount")
            },
            lines,
            totals,
            t("invoice.words"),
            MoneyAmount.Format(invoice.GrandTotalPaise),
            t("invoice.thanks"),
            invoice.Status == InvoiceStatus.Cancelled
                ? $"{t("invoice.cancelled")} — {invoice.CancelReason}"
                : null);
    }

    private static string ModeLabel(Func<string, string> t, PaymentMode mode) => mode switch
    {
        PaymentMode.Upi => t("common.upi"),
        PaymentMode.Card => t("common.card"),
        PaymentMode.Udhaar => t("nav.udhaar"),
        _ => t("common.cash")
    };

    private static string Trim(decimal value) =>
        value.ToString(value == decimal.Truncate(value) ? "0" : "0.##", CultureInfo.InvariantCulture);
}
