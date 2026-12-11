namespace AgriMunim.Core.Billing;

/// <summary>
/// Sequential receipt numbers per financial year, the same shape as invoice numbers. A receipt
/// number is never reused once printed (Business Rules §6).
/// </summary>
public static class ReceiptNumbering
{
    public static string Format(string financialYearLabel, int serial) =>
        $"RCPT/{financialYearLabel}/{serial:D4}";

    public static string NormalisePrefix(string? prefix) =>
        string.IsNullOrWhiteSpace(prefix) ? "RCPT" : prefix.Trim().ToUpperInvariant();
}
