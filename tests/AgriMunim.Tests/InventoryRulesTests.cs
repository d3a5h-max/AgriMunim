using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using Xunit;

namespace AgriMunim.Tests;

public class UnitsTests
{
    [Theory]
    [InlineData(1, MeasurementUnit.Kilogram, MeasurementUnit.Gram, 1000)]
    [InlineData(2.5, MeasurementUnit.Kilogram, MeasurementUnit.Gram, 2500)]
    [InlineData(1, MeasurementUnit.Quintal, MeasurementUnit.Kilogram, 100)]
    [InlineData(500, MeasurementUnit.Gram, MeasurementUnit.Kilogram, 0.5)]
    [InlineData(2, MeasurementUnit.Litre, MeasurementUnit.Millilitre, 2000)]
    [InlineData(1, MeasurementUnit.Dozen, MeasurementUnit.Piece, 12)]
    public void Units_convert_inside_their_family(decimal quantity, MeasurementUnit from, MeasurementUnit to, decimal expected)
    {
        Assert.True(Units.TryConvert(quantity, from, to, out var result));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(MeasurementUnit.Kilogram, MeasurementUnit.Litre)]
    [InlineData(MeasurementUnit.Packet, MeasurementUnit.Kilogram)]
    [InlineData(MeasurementUnit.Bag, MeasurementUnit.Gram)]
    [InlineData(MeasurementUnit.Bottle, MeasurementUnit.Millilitre)]
    public void Mixing_families_is_refused(MeasurementUnit from, MeasurementUnit to)
    {
        Assert.False(Units.TryConvert(1, from, to, out _));
    }

    [Fact]
    public void Same_unit_is_always_allowed()
    {
        Assert.True(Units.TryConvert(3, MeasurementUnit.Bag, MeasurementUnit.Bag, out var result));
        Assert.Equal(3, result);
    }

    [Fact]
    public void Round_trip_conversion_keeps_the_value()
    {
        Assert.True(Units.TryConvert(7.25m, MeasurementUnit.Quintal, MeasurementUnit.Gram, out var grams));
        Assert.True(Units.TryConvert(grams, MeasurementUnit.Gram, MeasurementUnit.Quintal, out var back));
        Assert.Equal(7.25m, back);
    }
}

public class ExpiryRulesTests
{
    private static readonly DateOnly Today = new(2026, 11, 28);

    [Theory]
    [InlineData(-1, ExpiryStatus.Expired)]
    [InlineData(0, ExpiryStatus.Critical)]
    [InlineData(7, ExpiryStatus.Critical)]
    [InlineData(8, ExpiryStatus.Warning)]
    [InlineData(30, ExpiryStatus.Warning)]
    [InlineData(90, ExpiryStatus.Warning)]
    [InlineData(91, ExpiryStatus.Fresh)]
    public void Status_follows_the_alert_periods(int days, ExpiryStatus expected)
    {
        var expiry = Today.AddDays(days);
        Assert.Equal(expected, ExpiryRules.Status(expiry, Today));
    }

    [Fact]
    public void Batch_without_expiry_is_not_an_alert()
    {
        Assert.Equal(ExpiryStatus.NoExpiry, ExpiryRules.Status(null, Today));
    }

    [Fact]
    public void Owner_configured_periods_are_used()
    {
        var expiry = Today.AddDays(45);
        Assert.Equal(ExpiryStatus.Warning, ExpiryRules.Status(expiry, Today));
        Assert.Equal(ExpiryStatus.Fresh, ExpiryRules.Status(expiry, Today, new[] { 30, 7 }));
        Assert.Equal(ExpiryStatus.Critical, ExpiryRules.Status(expiry, Today, new[] { 60, 45 }));
    }

    [Fact]
    public void Empty_period_list_falls_back_to_defaults()
    {
        Assert.Equal(ExpiryStatus.Warning, ExpiryRules.Status(Today.AddDays(60), Today, Array.Empty<int>()));
    }

    [Fact]
    public void Days_to_expiry_counts_negative_for_expired_batches()
    {
        Assert.Equal(-3, ExpiryRules.DaysToExpiry(Today.AddDays(-3), Today));
        Assert.Null(ExpiryRules.DaysToExpiry(null, Today));
    }
}

public class FefoTests
{
    private static readonly DateOnly Today = new(2026, 11, 28);

    private static ProductBatch Batch(string number, int? expiryDays, decimal quantity = 10, BatchState state = BatchState.Saleable) => new()
    {
        BatchNumber = number,
        ExpiryDate = expiryDays is null ? null : Today.AddDays(expiryDays.Value),
        Quantity = quantity,
        State = state
    };

    [Fact]
    public void Earliest_expiry_is_picked_first()
    {
        var ordered = ExpiryRules.PickFefo(new[]
        {
            Batch("B", 200),
            Batch("A", 30),
            Batch("C", 90)
        }, Today);

        Assert.Equal(new[] { "A", "C", "B" }, ordered.Select(b => b.BatchNumber));
    }

    [Fact]
    public void Undated_batches_come_last()
    {
        var ordered = ExpiryRules.PickFefo(new[] { Batch("NODATE", null), Batch("DATED", 100) }, Today);

        Assert.Equal(new[] { "DATED", "NODATE" }, ordered.Select(b => b.BatchNumber));
    }

    [Fact]
    public void Expired_damaged_recalled_and_empty_batches_are_excluded()
    {
        var ordered = ExpiryRules.PickFefo(new[]
        {
            Batch("EXPIRED", -1),
            Batch("DAMAGED", 50, state: BatchState.Damaged),
            Batch("RECALLED", 50, state: BatchState.Recalled),
            Batch("EMPTY", 50, quantity: 0),
            Batch("GOOD", 50)
        }, Today);

        Assert.Equal(new[] { "GOOD" }, ordered.Select(b => b.BatchNumber));
    }

    [Fact]
    public void Batch_expiring_today_is_still_saleable()
    {
        var batch = Batch("TODAY", 0);
        Assert.True(ExpiryRules.IsSaleable(batch, Today));
        Assert.Equal(ExpiryStatus.Critical, ExpiryRules.Status(batch.ExpiryDate, Today));
    }
}
