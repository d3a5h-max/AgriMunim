using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;

namespace AgriMunim.Core.Billing;

/// <summary>
/// Works out which invoices a repayment settles (Udhaar §4.4). Oldest outstanding invoice first,
/// and the owner may replace the automatic split with their own amounts.
/// </summary>
public static class UdhaarAllocator
{
    public static IReadOnlyList<PaymentAllocation> OldestFirst(long amountPaise, IEnumerable<OutstandingInvoice> outstanding)
    {
        if (amountPaise <= 0)
            throw new ArgumentOutOfRangeException(nameof(amountPaise), "A repayment must be more than zero.");

        var open = outstanding
            .Where(invoice => invoice.BalancePaise > 0)
            .OrderBy(invoice => invoice.Date)
            .ThenBy(invoice => invoice.InvoiceId)
            .ToList();

        if (open.Count == 0)
            throw new InvalidOperationException("This customer has no outstanding balance.");

        var total = open.Sum(invoice => invoice.BalancePaise);
        if (amountPaise > total)
            throw new InvalidOperationException(
                $"A repayment cannot be more than the outstanding balance of ₹{Amount.Format(total)}.");

        var allocations = new List<PaymentAllocation>();
        var left = amountPaise;
        foreach (var invoice in open)
        {
            if (left == 0) break;
            var take = Math.Min(left, invoice.BalancePaise);
            allocations.Add(new PaymentAllocation
            {
                InvoiceId = invoice.InvoiceId,
                InvoiceNumber = invoice.Number,
                AmountPaise = take
            });
            left -= take;
        }

        return allocations;
    }

    /// <summary>Checks an allocation the owner typed in before anything is written.</summary>
    public static void ValidateManual(
        long amountPaise,
        IEnumerable<OutstandingInvoice> outstanding,
        IEnumerable<PaymentAllocation> allocations)
    {
        if (amountPaise <= 0)
            throw new ArgumentOutOfRangeException(nameof(amountPaise), "A repayment must be more than zero.");

        var open = outstanding.ToDictionary(invoice => invoice.InvoiceId);
        var rows = allocations.Where(row => row.AmountPaise != 0).ToList();

        if (rows.Count == 0)
            throw new InvalidOperationException("Choose at least one invoice for this repayment.");

        foreach (var row in rows)
        {
            if (row.AmountPaise < 0)
                throw new InvalidOperationException("An allocated amount cannot be negative.");
            if (!open.TryGetValue(row.InvoiceId, out var invoice))
                throw new InvalidOperationException($"Invoice {row.InvoiceNumber} is not outstanding.");
            if (row.AmountPaise > invoice.BalancePaise)
                throw new InvalidOperationException(
                    $"Invoice {invoice.Number} has only ₹{Amount.Format(invoice.BalancePaise)} left.");
        }

        var sum = rows.Sum(row => row.AmountPaise);
        if (sum != amountPaise)
            throw new InvalidOperationException(
                $"The allocated amounts add up to ₹{Amount.Format(sum)} but the repayment is ₹{Amount.Format(amountPaise)}.");
    }

    public static bool IsFullySettled(IEnumerable<OutstandingInvoice> outstanding) =>
        outstanding.All(invoice => invoice.BalancePaise <= 0);
}
