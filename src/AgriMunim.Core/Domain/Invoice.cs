namespace AgriMunim.Core.Domain;

public enum PaymentMode
{
    Cash = 1,
    Upi = 2,
    Card = 3,
    Udhaar = 4
}

public enum InvoiceStatus
{
    Active = 0,
    Cancelled = 1
}

/// <summary>One billed quantity of one batch. Batch and product are kept as text snapshots too,
/// so an old invoice still prints correctly after a product is renamed or deactivated.</summary>
public sealed class InvoiceLine
{
    public long Id { get; set; }
    public long ProductId { get; set; }
    public long? BatchId { get; set; }
    public string Description { get; set; } = string.Empty;
    public string BatchNumber { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public MeasurementUnit Unit { get; set; }
    public long RatePaise { get; set; }
    public long DiscountPaise { get; set; }
    public decimal GstRatePercent { get; set; }
    public long TaxablePaise { get; set; }
    public long CgstPaise { get; set; }
    public long SgstPaise { get; set; }
    public long IgstPaise { get; set; }

    public long TaxPaise => CgstPaise + SgstPaise + IgstPaise;

    public long LineTotalPaise => TaxablePaise + TaxPaise;
}

public sealed class Invoice
{
    public long Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateOnly InvoiceDate { get; set; }
    public long? CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public bool InterState { get; set; }
    public long SubTotalPaise { get; set; }
    public long DiscountPaise { get; set; }
    public long TaxablePaise { get; set; }
    public long CgstPaise { get; set; }
    public long SgstPaise { get; set; }
    public long IgstPaise { get; set; }
    public long RoundOffPaise { get; set; }
    public long GrandTotalPaise { get; set; }
    public long PaidPaise { get; set; }

    /// <summary>Sales-return credit notes and other credits settled against this bill.</summary>
    public long CreditedPaise { get; set; }
    public PaymentMode PaymentMode { get; set; } = PaymentMode.Cash;
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Active;
    public string CancelReason { get; set; } = string.Empty;
    public List<InvoiceLine> Lines { get; set; } = new();

    public long TaxPaise => CgstPaise + SgstPaise + IgstPaise;

    public long BalancePaise => GrandTotalPaise - PaidPaise - CreditedPaise;
}
