using AgriMunim.Core.Domain;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class PaymentRepositoryTests : IDisposable
{
    private readonly string _path;
    private readonly AppDatabase _database;
    private readonly ProductRepository _products;
    private readonly BillingRepository _billing;
    private readonly PaymentRepository _payments;
    private readonly CustomerRepository _customers;
    private readonly long _customerId;
    private readonly long _productId;

    private static readonly DateOnly Today = new(2026, 11, 28);

    public PaymentRepositoryTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"agrimunim-payments-{Guid.NewGuid():N}.db");
        _database = new AppDatabase(_path);
        _database.Migrate();
        _products = new ProductRepository(_database);
        _billing = new BillingRepository(_database);
        _payments = new PaymentRepository(_database);
        _customers = new CustomerRepository(_database);

        _customerId = _customers.Add(new Customer { Name = "Ramesh Patil", Mobile = "9822012345", Village = "Wagholi" });
        _productId = _products.Add(new Product
        {
            Name = "Urea 45 kg",
            Unit = MeasurementUnit.Bag,
            GstRatePercent = 5m,
            MrpPaise = 35_000,
            SellingPricePaise = 30_000,
            RequiresBatch = true
        });
        _products.AddBatch(new ProductBatch { ProductId = _productId, BatchNumber = "U1", Quantity = 100 });
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = _path + suffix;
            if (File.Exists(file)) File.Delete(file);
        }
    }

    private Invoice Sell(decimal quantity, int day, long paidPaise = 0, DateOnly? dueDate = null)
    {
        var draft = new InvoiceDraft
        {
            Date = new DateOnly(2026, 11, day),
            DueDate = dueDate,
            CustomerId = _customerId,
            CustomerName = "Ramesh Patil",
            TaxApplicable = false,
            FinancialYearLabel = "2026-27",
            Prefix = "SAA",
            PaidPaise = paidPaise,
            Lines = new[] { new BillLineRequest(_productId, quantity, 30_000, 0) }
        };
        return _billing.Save(draft);
    }

    private RepaymentDraft Repay(long amountPaise, int day = 28, long? customerId = null) => new()
    {
        CustomerId = customerId ?? _customerId,
        CustomerName = "Ramesh Patil",
        Date = new DateOnly(2026, 11, day),
        AmountPaise = amountPaise,
        Mode = CollectionMode.Cash,
        FinancialYearLabel = "2026-27"
    };

    [Fact]
    public void Unpaid_invoice_shows_as_outstanding()
    {
        var invoice = Sell(2, 20);

        var outstanding = _payments.Outstanding(_customerId);

        Assert.Single(outstanding);
        Assert.Equal(invoice.GrandTotalPaise, outstanding[0].BalancePaise);
    }

    [Fact]
    public void Repayment_settles_the_oldest_invoice_and_takes_a_receipt_number()
    {
        var first = Sell(1, 10);
        Sell(1, 12);

        var payment = _payments.Save(Repay(30_000));

        Assert.Equal("RCPT/2026-27/0001", payment.ReceiptNumber);
        Assert.Equal(first.Id, Assert.Single(payment.Allocations).InvoiceId);
        Assert.Single(_payments.Outstanding(_customerId));
        Assert.Equal(30_000, _payments.TotalOutstanding(_customerId));
    }

    [Fact]
    public void Repayment_spanning_two_invoices_settles_both()
    {
        Sell(1, 10);
        Sell(1, 12);

        var payment = _payments.Save(Repay(45_000));

        Assert.Equal(2, payment.Allocations.Count);
        Assert.Equal(15_000, _payments.TotalOutstanding(_customerId));
    }

    [Fact]
    public void Full_repayment_clears_the_balance()
    {
        Sell(2, 10);

        _payments.Save(Repay(60_000));

        Assert.Empty(_payments.Outstanding(_customerId));
        Assert.Equal(0, _payments.TotalOutstanding(_customerId));
    }

    [Fact]
    public void Receipt_numbers_increase_and_never_repeat()
    {
        Sell(3, 10);

        var first = _payments.Save(Repay(10_000));
        var second = _payments.Save(Repay(10_000));

        Assert.Equal("RCPT/2026-27/0001", first.ReceiptNumber);
        Assert.Equal("RCPT/2026-27/0002", second.ReceiptNumber);
    }

    [Fact]
    public void Money_taken_at_billing_time_is_recorded_once()
    {
        Sell(2, 28, paidPaise: 30_000);

        var history = _payments.History(_customerId);

        Assert.Single(history);
        Assert.Equal(30_000, history[0].AmountPaise);
        Assert.Equal(30_000, _payments.TotalOutstanding(_customerId));
        Assert.Equal(30_000, _payments.Overview(Today).CollectedTodayPaise);
    }

    [Fact]
    public void Split_payments_are_recorded_per_method()
    {
        var draft = new InvoiceDraft
        {
            Date = Today,
            CustomerId = _customerId,
            CustomerName = "Ramesh Patil",
            TaxApplicable = false,
            FinancialYearLabel = "2026-27",
            PaidPaise = 60_000,
            PaymentMode = PaymentMode.Cash,
            Payments = new[] { new BillPayment(CollectionMode.Cash, 40_000), new BillPayment(CollectionMode.Upi, 20_000) },
            Lines = new[] { new BillLineRequest(_productId, 2m, 30_000, 0) }
        };

        _billing.Save(draft);

        var history = _payments.History(_customerId);
        Assert.Equal(2, history.Count);
        Assert.Contains(history, payment => payment.Mode == CollectionMode.Upi && payment.AmountPaise == 20_000);
        Assert.Equal(0, _payments.TotalOutstanding(_customerId));
    }

    [Fact]
    public void Split_payments_must_add_up()
    {
        var draft = new InvoiceDraft
        {
            Date = Today,
            CustomerId = _customerId,
            TaxApplicable = false,
            PaidPaise = 60_000,
            Payments = new[] { new BillPayment(CollectionMode.Cash, 50_000) },
            Lines = new[] { new BillLineRequest(_productId, 2m, 30_000, 0) }
        };

        var error = Assert.Throws<InvalidOperationException>(() => _billing.Save(draft));
        Assert.Contains("split payments", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Payment_above_the_bill_total_is_refused()
    {
        var draft = new InvoiceDraft
        {
            Date = Today,
            CustomerId = _customerId,
            TaxApplicable = false,
            PaidPaise = 99_000,
            Lines = new[] { new BillLineRequest(_productId, 1m, 30_000, 0) }
        };

        Assert.Throws<InvalidOperationException>(() => _billing.Save(draft));
    }

    [Fact]
    public void Duplicate_submission_is_refused()
    {
        Sell(2, 10);
        var token = Guid.NewGuid();
        var draft = Repay(10_000) with { ClientToken = token };

        _payments.Save(draft);

        var error = Assert.Throws<InvalidOperationException>(() =>
            _payments.Save(Repay(10_000) with { ClientToken = token }));
        Assert.Contains("already been recorded", error.Message);
        Assert.Single(_payments.History(_customerId));
    }

    [Fact]
    public void Manual_allocation_is_honoured()
    {
        var first = Sell(1, 10);
        var second = Sell(1, 12);

        _payments.Save(Repay(30_000) with
        {
            Allocations = new[] { new PaymentAllocation { InvoiceId = second.Id, AmountPaise = 30_000 } }
        });

        var outstanding = _payments.Outstanding(_customerId);
        Assert.Single(outstanding);
        Assert.Equal(first.Id, outstanding[0].InvoiceId);
    }

    [Fact]
    public void Overdue_is_counted_from_the_due_date()
    {
        Sell(1, 1, dueDate: new DateOnly(2026, 11, 10));
        Sell(1, 25, dueDate: new DateOnly(2026, 12, 20));

        var overview = _payments.Overview(Today);

        Assert.Equal(60_000, overview.OutstandingPaise);
        Assert.Equal(30_000, overview.OverduePaise);
        Assert.Equal(1, overview.CustomerCount);

        var overdue = _payments.Customers(UdhaarFilter.Overdue, Today);
        Assert.Equal(_customerId, Assert.Single(overdue).CustomerId);
    }

    [Fact]
    public void Statement_runs_a_balance_across_bills_and_payments()
    {
        Sell(1, 10);
        Sell(1, 20);
        _payments.Save(Repay(30_000, 25));

        var statement = _payments.Statement(_customerId);

        Assert.Equal(3, statement.Count);
        Assert.Equal(30_000, statement[0].BalancePaise);
        Assert.Equal(60_000, statement[1].BalancePaise);
        Assert.Equal(30_000, statement[2].BalancePaise);
        Assert.Equal(30_000, statement[2].CreditPaise);
        Assert.StartsWith("Payment RCPT/2026-27/0001", statement[2].Description);
    }

    [Fact]
    public void Collected_today_sums_only_todays_receipts()
    {
        Sell(1, 10);
        Sell(1, 28, paidPaise: 30_000);
        _payments.Save(Repay(10_000, 27));

        Assert.Equal(30_000, _payments.Overview(Today).CollectedTodayPaise);
    }

    [Fact]
    public void Cancelling_a_bill_removes_it_from_outstanding()
    {
        var invoice = Sell(1, 10);
        _billing.Cancel(invoice.Id, "Wrong item");

        Assert.Empty(_payments.Outstanding(_customerId));
    }
}
