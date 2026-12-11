namespace AgriMunim.Core.Domain;

public enum PurchaseStatus
{
    Active = 0,
    Cancelled = 1
}

public enum PurchaseOrderStatus
{
    Open = 0,
    Received = 1,
    Closed = 2,
    Cancelled = 3
}

/// <summary>What the shop owes a supplier on one purchase (Spec §7.3, §7.6).</summary>
public sealed class Purchase
{
    public long Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public long? PurchaseOrderId { get; set; }
    public long SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string SupplierInvoiceNumber { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public DateOnly? DueDate { get; set; }
    public long SubTotalPaise { get; set; }
    public long TaxPaise { get; set; }
    public long RoundOffPaise { get; set; }
    public long GrandTotalPaise { get; set; }
    public long PaidPaise { get; set; }

    /// <summary>Value of goods returned on a credit note; reduces what is owed without touching payments.</summary>
    public long CreditedPaise { get; set; }

    public PurchaseStatus Status { get; set; } = PurchaseStatus.Active;
    public string Notes { get; set; } = string.Empty;
    public List<PurchaseLine> Lines { get; } = new();

    public long BalancePaise => GrandTotalPaise - PaidPaise - CreditedPaise;

    public bool IsOverdue(DateOnly today) => Status == PurchaseStatus.Active && BalancePaise > 0 && DueDate.HasValue && DueDate.Value < today;
}

public sealed class PurchaseLine
{
    public long Id { get; set; }
    public long PurchaseId { get; set; }
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public long? BatchId { get; set; }
    public string BatchNumber { get; set; } = string.Empty;
    public DateOnly? ExpiryDate { get; set; }
    public decimal QuantityOrdered { get; set; }
    public decimal QuantityReceived { get; set; }
    public decimal QuantityReturned { get; set; }
    public long RatePaise { get; set; }
    public decimal GstRatePercent { get; set; }
    public long TaxablePaise { get; set; }
    public long TaxPaise { get; set; }
    public long LineTotalPaise => TaxablePaise + TaxPaise;
}

/// <summary>An order that has not touched stock yet (Spec §7.4).</summary>
public sealed class PurchaseOrder
{
    public long Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public long SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDate { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Open;
    public string Notes { get; set; } = string.Empty;
    public List<PurchaseOrderLine> Lines { get; } = new();

    public bool IsFullyReceived => Lines.All(line => line.QuantityReceived >= line.QuantityOrdered);
}

public sealed class PurchaseOrderLine
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public decimal QuantityOrdered { get; set; }
    public decimal QuantityReceived { get; set; }
    public long RatePaise { get; set; }
    public decimal GstRatePercent { get; set; }
    public decimal Pending => Math.Max(0, QuantityOrdered - QuantityReceived);
}

/// <summary>Goods sent back to the supplier, batch by batch (Spec §7.7).</summary>
public sealed class PurchaseReturn
{
    public long Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public long PurchaseId { get; set; }
    public long SupplierId { get; set; }
    public DateOnly Date { get; set; }
    public string Reason { get; set; } = string.Empty;

    /// <summary>True when the supplier adjusts the bill; false when money comes back as a payment adjustment.</summary>
    public bool CreditNote { get; set; } = true;

    public long TotalPaise { get; set; }

    /// <summary>Money the supplier paid back for this return.</summary>
    public long RefundPaise { get; set; }
    public List<PurchaseReturnLine> Lines { get; } = new();
}

public sealed class PurchaseReturnLine
{
    public long Id { get; set; }
    public long ReturnId { get; set; }
    public long PurchaseLineId { get; set; }
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public long? BatchId { get; set; }
    public decimal Quantity { get; set; }
    public long RatePaise { get; set; }
    public long AmountPaise => (long)Math.Round(RatePaise * Quantity, MidpointRounding.AwayFromZero);
}

/// <summary>A purchase with money still owed to the supplier (Spec §7.6).</summary>
public sealed record OutstandingPurchase(
    long PurchaseId,
    string Number,
    DateOnly Date,
    DateOnly? DueDate,
    long GrandTotalPaise,
    long PaidPaise,
    long CreditedPaise)
{
    public long BalancePaise => GrandTotalPaise - PaidPaise - CreditedPaise;
}

public sealed record SupplierAllocationRow(long PurchaseId, string PurchaseNumber, long AmountPaise);

/// <summary>Money the shop paid a supplier, settled against purchases (Spec §7.2).</summary>
public sealed class SupplierPayment
{
    public long Id { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public long SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public long AmountPaise { get; set; }
    public CollectionMode Mode { get; set; } = CollectionMode.Cash;
    public string Reference { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public List<SupplierAllocationRow> Allocations { get; } = new();
}
