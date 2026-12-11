using System.Globalization;
using System.IO;
using AgriMunim.Core.Billing;
using AgriMunim.Core.Domain;
using AgriMunim.Data;

namespace AgriMunim.Desktop.Services;

/// <summary>Where invoice PDFs live: beside the database, one folder per year.</summary>
public static class InvoiceFiles
{
    public static string Folder(AppSession session) =>
        Path.Combine(Path.GetDirectoryName(session.Database.FilePath) ?? ".", "invoices");

    public static string DefaultPath(AppSession session, Invoice invoice)
    {
        var name = string.Concat(invoice.Number.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        return Path.Combine(
            Folder(session),
            invoice.InvoiceDate.Year.ToString(CultureInfo.InvariantCulture),
            name + ".pdf");
    }

    public static InvoicePrintModel Model(AppSession session, Invoice invoice, Customer? customer) =>
        InvoicePrintModel.From(invoice, session.Profile, customer, session.Profile.InvoiceLanguage);

    public static string Save(AppSession session, Invoice invoice)
    {
        var customer = invoice.CustomerId is { } id ? new CustomerRepository(session.Database).Get(id) : null;
        var path = DefaultPath(session, invoice);
        InvoicePrinter.SavePdf(Model(session, invoice, customer), path);
        return path;
    }
}
