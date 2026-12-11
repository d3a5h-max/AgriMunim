using System.Globalization;

namespace AgriMunim.Core.Money;

/// <summary>
/// Indian-numbering amount in words for invoice footers: lakh and crore groups, whole rupees and
/// paise, e.g. 125050 paise => "One Thousand Two Hundred Fifty Rupees and Fifty Paise Only".
/// </summary>
public static class AmountInWords
{
    private static readonly string[] Ones =
    {
        "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine",
        "Ten", "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen",
        "Seventeen", "Eighteen", "Nineteen"
    };

    private static readonly string[] Tens =
    {
        "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"
    };

    public static string Format(long paise)
    {
        var negative = paise < 0;
        var absolute = Math.Abs(paise);
        var rupees = absolute / 100;
        var paisePart = absolute % 100;

        var words = rupees == 0 ? "Zero Rupees" : IndianGroups(rupees) + (rupees == 1 ? " Rupee" : " Rupees");
        if (paisePart > 0)
            words += " and " + UnderHundred(paisePart) + (paisePart == 1 ? " Paise" : " Paise");

        words += " Only";
        return negative ? "Minus " + words : words;
    }

    private static string IndianGroups(long value)
    {
        var parts = new List<string>();
        var crore = value / 10_000_000;
        var lakh = value / 100_000 % 100;
        var thousand = value / 1_000 % 100;
        var rest = value % 1_000;

        if (crore > 0) parts.Add(IndianGroups(crore) + " Crore");
        if (lakh > 0) parts.Add(UnderHundred(lakh) + " Lakh");
        if (thousand > 0) parts.Add(UnderHundred(thousand) + " Thousand");
        if (rest > 0)
        {
            var hundreds = rest / 100;
            var remainder = rest % 100;
            if (hundreds > 0) parts.Add(Ones[hundreds] + " Hundred");
            if (remainder > 0) parts.Add(UnderHundred(remainder));
        }

        return string.Join(" ", parts);
    }

    private static string UnderHundred(long value) =>
        value < 20
            ? Ones[value]
            : value % 10 == 0
                ? Tens[value / 10]
                : Tens[value / 10] + " " + Ones[value % 10];

    /// <summary>Two-decimal rupee text used on printed totals.</summary>
    public static string Rupees(long paise) =>
        (paise / 100m).ToString("N2", CultureInfo.GetCultureInfo("en-IN"));
}
