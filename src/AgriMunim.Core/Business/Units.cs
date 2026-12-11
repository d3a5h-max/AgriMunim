using AgriMunim.Core.Domain;

namespace AgriMunim.Core.Business;

public static class Units
{
    public static readonly IReadOnlyList<MeasurementUnit> All = new[]
    {
        MeasurementUnit.Packet,
        MeasurementUnit.Kilogram,
        MeasurementUnit.Gram,
        MeasurementUnit.Litre,
        MeasurementUnit.Millilitre,
        MeasurementUnit.Quintal,
        MeasurementUnit.Bag,
        MeasurementUnit.Bottle,
        MeasurementUnit.Piece,
        MeasurementUnit.Dozen
    };

    public static string Label(MeasurementUnit unit) => unit switch
    {
        MeasurementUnit.Kilogram => "kg",
        MeasurementUnit.Gram => "g",
        MeasurementUnit.Litre => "L",
        MeasurementUnit.Millilitre => "ml",
        MeasurementUnit.Quintal => "quintal",
        MeasurementUnit.Bag => "bag",
        MeasurementUnit.Bottle => "bottle",
        MeasurementUnit.Piece => "pc",
        MeasurementUnit.Dozen => "dozen",
        _ => "packet"
    };

    /// <summary>
    /// Weight, volume and count each convert inside their own family; mixing families is refused
    /// rather than guessed, because a wrong conversion changes stock silently.
    /// </summary>
    public static bool TryConvert(decimal quantity, MeasurementUnit from, MeasurementUnit to, out decimal result)
    {
        result = 0m;
        if (from == to)
        {
            result = quantity;
            return true;
        }

        if (Family(from) != Family(to) || Family(from) == UnitFamily.None) return false;

        result = quantity * Factor(from) / Factor(to);
        return true;
    }

    private static decimal Factor(MeasurementUnit unit) => unit switch
    {
        MeasurementUnit.Gram => 1m,
        MeasurementUnit.Kilogram => 1_000m,
        MeasurementUnit.Quintal => 100_000m,
        MeasurementUnit.Millilitre => 1m,
        MeasurementUnit.Litre => 1_000m,
        MeasurementUnit.Dozen => 12m,
        _ => 1m
    };

    private static UnitFamily Family(MeasurementUnit unit) => unit switch
    {
        MeasurementUnit.Gram or MeasurementUnit.Kilogram or MeasurementUnit.Quintal => UnitFamily.Weight,
        MeasurementUnit.Millilitre or MeasurementUnit.Litre => UnitFamily.Volume,
        MeasurementUnit.Dozen or MeasurementUnit.Piece => UnitFamily.Count,
        _ => UnitFamily.None
    };

    private enum UnitFamily
    {
        None,
        Weight,
        Volume,
        Count
    }
}
