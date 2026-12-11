namespace AgriMunim.Core.Domain;

public enum MeasurementUnit
{
    Packet = 1,
    Kilogram = 2,
    Gram = 3,
    Litre = 4,
    Millilitre = 5,
    Quintal = 6,
    Bag = 7,
    Bottle = 8,
    Piece = 9,
    Dozen = 10
}

public enum BatchState
{
    Saleable = 0,
    Damaged = 1,
    Recalled = 2
}

public enum StockMovementType
{
    Opening = 1,
    Purchase = 2,
    Sale = 3,
    Adjustment = 4,
    Damage = 5,
    ExpiryWriteOff = 6,
    PurchaseReturn = 7,
    SaleReturn = 8
}

/// <summary>A catalogue entry. Prices are paise; quantity is in the product's own unit.</summary>
public sealed class Product
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Brand { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public MeasurementUnit Unit { get; set; } = MeasurementUnit.Packet;
    public string HsnCode { get; set; } = string.Empty;
    public decimal GstRatePercent { get; set; } = 18m;
    public long MrpPaise { get; set; }
    public long PurchasePricePaise { get; set; }
    public long SellingPricePaise { get; set; }
    public decimal MinimumStock { get; set; }
    public bool RequiresBatch { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

/// <summary>One received lot of a product; quantity and cost belong to the lot, not the product.</summary>
public sealed class ProductBatch
{
    public long Id { get; set; }
    public long ProductId { get; set; }
    public string BatchNumber { get; set; } = string.Empty;
    public DateOnly? ManufactureDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public decimal Quantity { get; set; }
    public long CostPaise { get; set; }
    public BatchState State { get; set; } = BatchState.Saleable;
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
}
