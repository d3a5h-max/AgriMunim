namespace AgriMunim.Core.Domain;

/// <summary>Methods money can actually arrive by. Udhaar is not a collection method: it is the unpaid part.</summary>
public enum CollectionMode
{
    Cash = 1,
    Upi = 2,
    BankTransfer = 3,
    Card = 4
}

/// <summary>One receipt of money from a customer, split across outstanding invoices by <see cref="PaymentAllocation"/>.</summary>
public sealed class Payment
{
    public long Id { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public long? CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public long AmountPaise { get; set; }
    public CollectionMode Mode { get; set; } = CollectionMode.Cash;
    public string Reference { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public List<PaymentAllocation> Allocations { get; } = new();
}

/// <summary>How much of a payment settles one invoice. Allocation history is never rewritten.</summary>
public sealed class PaymentAllocation
{
    public long PaymentId { get; set; }
    public long InvoiceId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public long AmountPaise { get; set; }
}

/// <summary>An invoice with money still owed on it (Udhaar §4.3).</summary>
public sealed record OutstandingInvoice(
    long InvoiceId,
    string Number,
    DateOnly Date,
    DateOnly? DueDate,
    long GrandTotalPaise,
    long PaidPaise)
{
    public long BalancePaise => GrandTotalPaise - PaidPaise;

    public bool IsOverdue(DateOnly today) => BalancePaise > 0 && DueDate.HasValue && DueDate.Value < today;

    public int DaysOverdue(DateOnly today) =>
        IsOverdue(today) ? today.DayNumber - DueDate!.Value.DayNumber : 0;
}
