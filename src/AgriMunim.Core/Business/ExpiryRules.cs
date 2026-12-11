using AgriMunim.Core.Domain;

namespace AgriMunim.Core.Business;

public enum ExpiryStatus
{
    NoExpiry = 0,
    Fresh = 1,
    Warning = 2,
    Critical = 3,
    Expired = 4
}

/// <summary>
/// Batch and expiry rules from Business Rules §4: expired batches are blocked from billing,
/// near-expiry batches raise alerts at the owner's configured periods.
/// </summary>
public static class ExpiryRules
{
    public static readonly IReadOnlyList<int> DefaultAlertDays = new[] { 90, 60, 30, 7 };

    public static ExpiryStatus Status(DateOnly? expiry, DateOnly today, IReadOnlyList<int>? alertDays = null)
    {
        if (expiry is null) return ExpiryStatus.NoExpiry;

        var days = expiry.Value.DayNumber - today.DayNumber;
        if (days < 0) return ExpiryStatus.Expired;

        var periods = alertDays is { Count: > 0 } ? alertDays : DefaultAlertDays;
        if (days <= periods.Min()) return ExpiryStatus.Critical;
        return days <= periods.Max() ? ExpiryStatus.Warning : ExpiryStatus.Fresh;
    }

    public static int? DaysToExpiry(DateOnly? expiry, DateOnly today) =>
        expiry is null ? null : expiry.Value.DayNumber - today.DayNumber;

    /// <summary>Damaged, recalled and expired stock can never be billed normally.</summary>
    public static bool IsSaleable(ProductBatch batch, DateOnly today) =>
        batch.State == BatchState.Saleable &&
        batch.Quantity > 0 &&
        Status(batch.ExpiryDate, today) != ExpiryStatus.Expired;

    /// <summary>FEFO: first expiring, first out, with undated batches last.</summary>
    public static IReadOnlyList<ProductBatch> PickFefo(IEnumerable<ProductBatch> batches, DateOnly today) =>
        batches
            .Where(batch => IsSaleable(batch, today))
            .OrderBy(batch => batch.ExpiryDate ?? DateOnly.MaxValue)
            .ThenBy(batch => batch.BatchNumber, StringComparer.Ordinal)
            .ToList();
}
