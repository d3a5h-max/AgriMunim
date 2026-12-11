namespace AgriMunim.Core.Purchases;

/// <summary>
/// Document numbers for purchases, purchase orders and supplier returns. Each series runs per
/// financial year and a number is never reused.
/// </summary>
public static class PurchaseNumbering
{
    public static string Purchase(string financialYearLabel, int serial) => $"PUR/{financialYearLabel}/{serial:D4}";

    public static string Order(string financialYearLabel, int serial) => $"PO/{financialYearLabel}/{serial:D4}";

    public static string Return(string financialYearLabel, int serial) => $"RET/{financialYearLabel}/{serial:D4}";

    public static string SupplierReceipt(string financialYearLabel, int serial) => $"SPAY/{financialYearLabel}/{serial:D4}";
}
