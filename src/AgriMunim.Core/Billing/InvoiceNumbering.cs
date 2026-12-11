namespace AgriMunim.Core.Billing;

/// <summary>
/// Sequential numbering per financial year (Business Rules §6). The serial is owned by the
/// database, so a cancelled invoice still consumes its number and numbers are never reused.
/// </summary>
public static class InvoiceNumbering
{
    public static string Format(string prefix, string financialYearLabel, int serial) =>
        $"{NormalisePrefix(prefix)}/{financialYearLabel}/{serial:D4}";

    public static string NormalisePrefix(string? prefix) =>
        string.IsNullOrWhiteSpace(prefix) ? "INV" : prefix.Trim().ToUpperInvariant();
}
