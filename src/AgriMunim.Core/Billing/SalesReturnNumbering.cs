namespace AgriMunim.Core.Billing;

public static class SalesReturnNumbering
{
    public static string CreditNote(string financialYearLabel, int serial) => $"SR/{financialYearLabel}/{serial:D4}";
}
