namespace AgriMunim.Core.Business;

/// <summary>Indian financial year, 1 April to 31 March (Business Rules §2.4).</summary>
public readonly record struct FinancialYear(int StartYear)
{
    public static FinancialYear Containing(DateOnly date) =>
        new(date.Month >= 4 ? date.Year : date.Year - 1);

    public DateOnly Start => new(StartYear, 4, 1);

    public DateOnly End => new(StartYear + 1, 3, 31);

    public bool Contains(DateOnly date) => date >= Start && date <= End;

    /// <summary>Label written on invoices, for example 2026-27.</summary>
    public string Label => $"{StartYear}-{(StartYear + 1) % 100:D2}";
}
