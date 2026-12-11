using System.Globalization;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Localization;
using MoneyAmount = AgriMunim.Core.Money.AmountInWords;

namespace AgriMunim.Core.Billing;

public sealed record ReceiptAllocation(string InvoiceNumber, string Amount);

/// <summary>What a payment receipt shows. Used for customer Udhaar receipts.</summary>
public sealed record ReceiptPrintModel(
    string Title,
    InvoicePaper Paper,
    string ShopName,
    IReadOnlyList<string> ShopDetails,
    IReadOnlyList<InvoicePrintField> Fields,
    IReadOnlyList<ReceiptAllocation> Allocations,
    string AppliedToLabel,
    string AmountInWordsText,
    string FooterNote)
{
    public static ReceiptPrintModel FromPayment(
        Payment payment,
        BusinessProfile profile,
        string customerName,
        IReadOnlyList<ReceiptAllocation> allocations,
        long remainingBalancePaise,
        AppLanguage language,
        string? paperSize = null)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(profile);

        var t = (string key) => AppStrings.T(language, key);
        var details = new List<string>();
        var address = string.Join(", ", new[]
        {
            profile.AddressLine1,
            profile.AddressLine2,
            string.IsNullOrWhiteSpace(profile.PinCode) ? profile.City : $"{profile.City} - {profile.PinCode}"
        }.Where(part => !string.IsNullOrWhiteSpace(part)));
        if (address.Length > 0) details.Add(address);
        if (!string.IsNullOrWhiteSpace(profile.MobileNumber)) details.Add(profile.MobileNumber);
        if (!string.IsNullOrWhiteSpace(profile.Gstin)) details.Add(profile.Gstin);

        var fields = new List<InvoicePrintField>
        {
            new(t("invoice.receiptNo"), payment.ReceiptNumber),
            new(t("invoice.date"), payment.Date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)),
            new(t("invoice.receivedFrom"), customerName),
            new(t("invoice.mode"), ModeLabel(t, payment.Mode)),
            new(t("invoice.amount"), MoneyAmount.Rupees(payment.AmountPaise)),
            new(t("invoice.remaining"), MoneyAmount.Rupees(remainingBalancePaise))
        };

        return new ReceiptPrintModel(
            t("invoice.receipt"),
            InvoicePapers.Parse(paperSize ?? profile.PaperSize),
            profile.ShopName,
            details,
            fields,
            allocations,
            t("invoice.appliedTo"),
            MoneyAmount.Format(payment.AmountPaise),
            t("invoice.thanks"));
    }

    public static ReceiptPrintModel FromSupplierPayment(
        SupplierPayment payment,
        BusinessProfile profile,
        IReadOnlyList<ReceiptAllocation> allocations,
        long remainingPayablePaise,
        AppLanguage language)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(profile);

        var t = (string key) => AppStrings.T(language, key);
        var details = new List<string>();
        var address = string.Join(", ", new[]
        {
            profile.AddressLine1,
            profile.AddressLine2,
            string.IsNullOrWhiteSpace(profile.PinCode) ? profile.City : $"{profile.City} - {profile.PinCode}"
        }.Where(part => !string.IsNullOrWhiteSpace(part)));
        if (address.Length > 0) details.Add(address);
        if (!string.IsNullOrWhiteSpace(profile.MobileNumber)) details.Add(profile.MobileNumber);
        if (!string.IsNullOrWhiteSpace(profile.Gstin)) details.Add(profile.Gstin);

        var fields = new List<InvoicePrintField>
        {
            new(t("invoice.receiptNo"), payment.ReceiptNumber),
            new(t("invoice.date"), payment.Date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)),
            new(t("invoice.paidTo"), payment.SupplierName),
            new(t("invoice.mode"), ModeLabel(t, payment.Mode)),
            new(t("invoice.amount"), MoneyAmount.Rupees(payment.AmountPaise)),
            new(t("invoice.payable"), MoneyAmount.Rupees(remainingPayablePaise))
        };

        return new ReceiptPrintModel(
            t("invoice.paymentVoucher"),
            InvoicePapers.Parse(profile.PaperSize),
            profile.ShopName,
            details,
            fields,
            allocations,
            t("invoice.appliedTo"),
            MoneyAmount.Format(payment.AmountPaise),
            t("invoice.thanks"));
    }

    private static string ModeLabel(Func<string, string> t, CollectionMode mode) => mode switch
    {
        CollectionMode.Upi => t("common.upi"),
        CollectionMode.BankTransfer => t("common.bankTransfer"),
        CollectionMode.Card => t("common.card"),
        _ => t("common.cash")
    };
}
