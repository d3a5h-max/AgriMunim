using AgriMunim.Core.Billing;
using AgriMunim.Core.Domain;
using Xunit;

namespace AgriMunim.Tests;

public sealed class UdhaarAllocatorTests
{
    private static OutstandingInvoice Invoice(long id, int day, long total, long paid = 0) =>
        new(id, $"INV/2026-27/{id:D4}", new DateOnly(2026, 11, day), new DateOnly(2026, 11, day), total, paid);

    [Fact]
    public void Oldest_invoice_is_settled_first()
    {
        var allocations = UdhaarAllocator.OldestFirst(500, new[] { Invoice(2, 5, 400), Invoice(1, 2, 400) });

        Assert.Equal(new long[] { 1, 2 }, allocations.Select(row => row.InvoiceId));
        Assert.Equal(400, allocations[0].AmountPaise);
        Assert.Equal(100, allocations[1].AmountPaise);
    }

    [Fact]
    public void Invoice_number_carries_into_the_allocation()
    {
        var allocations = UdhaarAllocator.OldestFirst(100, new[] { Invoice(3, 2, 400) });

        Assert.Equal("INV/2026-27/0003", allocations[0].InvoiceNumber);
    }

    [Fact]
    public void Paid_invoices_are_skipped()
    {
        var allocations = UdhaarAllocator.OldestFirst(100, new[] { Invoice(1, 1, 400, 400), Invoice(2, 2, 400) });

        Assert.Single(allocations);
        Assert.Equal(2, allocations[0].InvoiceId);
    }

    [Fact]
    public void Repayment_larger_than_balance_is_rejected()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            UdhaarAllocator.OldestFirst(901, new[] { Invoice(1, 1, 400), Invoice(2, 2, 500) }));

        Assert.Contains("outstanding balance", error.Message);
    }

    [Fact]
    public void Zero_repayment_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UdhaarAllocator.OldestFirst(0, new[] { Invoice(1, 1, 400) }));
    }

    [Fact]
    public void Repayment_with_nothing_outstanding_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => UdhaarAllocator.OldestFirst(100, Array.Empty<OutstandingInvoice>()));
    }

    [Fact]
    public void Manual_allocation_must_add_up_to_the_repayment()
    {
        var error = Assert.Throws<InvalidOperationException>(() => UdhaarAllocator.ValidateManual(
            500,
            new[] { Invoice(1, 1, 400) },
            new[] { new PaymentAllocation { InvoiceId = 1, AmountPaise = 300 } }));

        Assert.Contains("add up to", error.Message);
    }

    [Fact]
    public void Manual_allocation_cannot_exceed_one_bill()
    {
        var error = Assert.Throws<InvalidOperationException>(() => UdhaarAllocator.ValidateManual(
            600,
            new[] { Invoice(1, 1, 400), Invoice(2, 2, 400) },
            new[]
            {
                new PaymentAllocation { InvoiceId = 1, AmountPaise = 600 },
                new PaymentAllocation { InvoiceId = 2, AmountPaise = 0 }
            }));

        Assert.Contains("only", error.Message);
    }

    [Fact]
    public void A_valid_manual_allocation_passes()
    {
        UdhaarAllocator.ValidateManual(
            600,
            new[] { Invoice(1, 1, 400), Invoice(2, 2, 400) },
            new[]
            {
                new PaymentAllocation { InvoiceId = 1, AmountPaise = 200 },
                new PaymentAllocation { InvoiceId = 2, AmountPaise = 400 }
            });
    }

    [Fact]
    public void Fully_paid_customer_reads_as_settled()
    {
        Assert.True(UdhaarAllocator.IsFullySettled(new[] { Invoice(1, 1, 400, 400) }));
        Assert.False(UdhaarAllocator.IsFullySettled(new[] { Invoice(1, 1, 400, 399) }));
    }
}
