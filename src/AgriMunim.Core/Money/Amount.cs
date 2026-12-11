namespace AgriMunim.Core.Money;

/// <summary>
/// All persisted money is integer paise so that SQLite never stores a floating-point rupee value.
/// Conversions and rounding live here so invoice lines, totals and reports cannot disagree.
/// </summary>
public static class Amount
{
    public static long ToPaise(decimal rupees) =>
        (long)decimal.Round(rupees * 100m, 0, MidpointRounding.AwayFromZero);

    public static decimal FromPaise(long paise) => paise / 100m;

    /// <summary>Rupee amount rounded to two decimals, half away from zero.</summary>
    public static decimal Round2(decimal value) =>
        decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Invoice grand total rounded to the nearest whole rupee.</summary>
    public static long RoundToRupee(long paise) =>
        ToPaise(decimal.Round(FromPaise(paise), 0, MidpointRounding.AwayFromZero));

    public static string Format(long paise) =>
        FromPaise(paise).ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("en-IN"));
}
