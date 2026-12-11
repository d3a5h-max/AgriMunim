using AgriMunim.Core.Billing;
using AgriMunim.Core.Domain;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class SaleReturnRepositoryTests : IDisposable
{
    private readonly string _path;
    private readonly AppDatabase _database;
    private readonly ProductRepository _products;
    private readonly BillingRepository _billing;
    private readonly SaleReturnRepository _returns;
    private readonly PaymentRepository _payments;

    public SaleReturnRepositoryTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"agrimunim-salereturn-{Guid.NewGuid():N}.db");
        _database = new AppDatabase(_path);
        _database.Migrate();
        _products = new ProductRepository(_database);
        _billing = new BillingRepository(_database);
        _returns = new SaleReturnRepository(_database);
        _payments = new PaymentRepository(_database);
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

    private (long ProductId, Invoice Invoice) Sold(decimal quantity = 4)
    {
        var customerId = new CustomerRepository(_database).Add(new Customer
        {
            Name = "Ramesh Patil",
            Mobile = "9876543210",
            Village = "Wagholi"
        });
        var productId = _products.Add(new Product
        {
            Name = "Urea 45kg", Brand = "Test", Category = "Fertiliser",
            Unit = MeasurementUnit.Bag, GstRatePercent = 5m,
            MrpPaise = 30_000, SellingPricePaise = 25_000
        });
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "B1", Quantity = 20 });
        var invoice = _billing.Save(new InvoiceDraft
        {
            Date = new DateOnly(2026, 11, 28),
            FinancialYearLabel = "2026-27",
            Prefix = "SAA",
            CustomerId = customerId,
            CustomerName = "Ramesh Patil",
            PaymentMode = PaymentMode.Udhaar,
            PaidPaise = 0,
            Lines = new[] { new BillLineRequest(productId, quantity, 25_000, 0) }
        });
        return (productId, invoice);
    }

    private void CollectInFull(Invoice invoice)
    {
        _payments.Save(new RepaymentDraft
        {
            CustomerId = invoice.CustomerId ?? 0,
            CustomerName = invoice.CustomerName,
            Date = new DateOnly(2026, 11, 28),
            AmountPaise = invoice.GrandTotalPaise,
            Mode = CollectionMode.Cash,
            FinancialYearLabel = "2026-27"
        });
    }

    private SalesReturnDraft Draft(Invoice invoice, decimal quantity, SalesReturnSettlement settlement) => new()
    {
        InvoiceId = invoice.Id,
        Date = new DateOnly(2026, 11, 29),
        FinancialYearLabel = "2026-27",
        Reason = "Farmer brought it back",
        Condition = ReturnCondition.Saleable,
        Settlement = settlement,
        Quantities = new[] { (invoice.Lines[0].Id, quantity) }
    };

    [Fact]
    public void Saleable_return_restocks_and_credits_the_receivable()
    {
        var (productId, invoice) = Sold();
        var before = _products.TotalStock(productId);

        var creditNote = _returns.Create(Draft(invoice, 1, SalesReturnSettlement.UdhaarAdjustment));

        Assert.StartsWith("SR/2026-27/", creditNote.Number);
        Assert.Equal(invoice.GrandTotalPaise / 4, creditNote.TotalPaise);
        Assert.Equal(before + 1m, _products.TotalStock(productId));

        var stored = _billing.Get(invoice.Id)!;
        Assert.Equal(creditNote.TotalPaise, stored.CreditedPaise);
        Assert.Equal(invoice.GrandTotalPaise - creditNote.TotalPaise, stored.BalancePaise);
        if (invoice.CustomerId is { } customerId)
        {
            Assert.Equal(invoice.GrandTotalPaise - creditNote.TotalPaise, _payments.Outstanding(customerId).Single().BalancePaise);
        }
    }

    [Fact]
    public void Damaged_return_is_written_off_not_restocked()
    {
        var (productId, invoice) = Sold();
        var before = _products.TotalStock(productId);
        var draft = Draft(invoice, 2, SalesReturnSettlement.UdhaarAdjustment) with
        {
            Condition = ReturnCondition.Damaged
        };

        _returns.Create(draft);

        Assert.Equal(before, _products.TotalStock(productId));
        Assert.Equal(invoice.GrandTotalPaise / 2, _billing.Get(invoice.Id)!.CreditedPaise);
    }

    [Fact]
    public void Cash_refund_needs_money_already_paid_on_the_bill()
    {
        var (productId, invoice) = Sold();
        var draft = Draft(invoice, 2, SalesReturnSettlement.CashRefund);

        var exception = Assert.Throws<InvalidOperationException>(() => _returns.Create(draft));
        Assert.Contains("no money received", exception.Message);
        Assert.Equal(0, _billing.Get(invoice.Id)!.CreditedPaise);
    }

    [Fact]
    public void Returning_more_than_sold_is_rejected()
    {
        var (_, invoice) = Sold(2);

        Assert.Throws<InvalidOperationException>(() => _returns.Create(Draft(invoice, 3, SalesReturnSettlement.UdhaarAdjustment)));
    }

    [Fact]
    public void Serial_numbers_increment_within_the_year()
    {
        var (_, first) = Sold();
        var (_, second) = Sold();

        var one = _returns.Create(Draft(first, 1, SalesReturnSettlement.UdhaarAdjustment));
        var two = _returns.Create(Draft(second, 1, SalesReturnSettlement.UdhaarAdjustment));

        Assert.NotEqual(one.Number, two.Number);
        Assert.EndsWith("0001", one.Number);
        Assert.EndsWith("0002", two.Number);
    }

    [Fact]
    public void Second_return_cannot_exceed_what_is_left_on_the_line()
    {
        var (_, invoice) = Sold(3);
        _returns.Create(Draft(invoice, 2, SalesReturnSettlement.UdhaarAdjustment));

        var fetched = _billing.Get(invoice.Id)!;
        Assert.Equal(2m, _returns.ReturnedByLine(fetched.Id)[fetched.Lines[0].Id]);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            _returns.Create(Draft(fetched, 2, SalesReturnSettlement.UdhaarAdjustment)));
        Assert.Contains("only 1", exception.Message);
    }

    [Fact]
    public void Cash_refund_pays_back_and_reduces_the_cash_position()
    {
        var (_, invoice) = Sold();
        var sold = _billing.Get(invoice.Id)!;
        CollectInFull(sold);

        var creditNote = _returns.Create(Draft(sold, 2, SalesReturnSettlement.CashRefund));

        Assert.Equal(creditNote.TotalPaise, creditNote.RefundPaise);
        Assert.Equal(creditNote.TotalPaise, _billing.Get(sold.Id)!.CreditedPaise);

        var cash = new CashPositionRepository(_database).Cash(new DateOnly(2026, 11, 29), new DateOnly(2026, 11, 29));
        Assert.Equal(creditNote.RefundPaise, cash.SalesRefundsPaise);
    }

    [Fact]
    public void Returns_report_lists_products_reasons_and_credits()
    {
        var (_, invoice) = Sold();
        var creditNote = _returns.Create(Draft(invoice, 1, SalesReturnSettlement.UdhaarAdjustment));

        var report = new AgriMunim.Data.Reports.ReportRepository(_database)
            .Returns(new DateOnly(2026, 11, 29), new DateOnly(2026, 11, 29));

        Assert.Equal(1, report.ReturnCount);
        Assert.Equal(creditNote.TotalPaise, report.TotalCreditPaise);
        Assert.Equal(0, report.CashRefundPaise);
        var row = Assert.Single(report.Rows);
        Assert.Equal("Urea 45kg", row.ProductName);
        Assert.Equal("Farmer brought it back", row.Reason);
        Assert.Equal(creditNote.TotalPaise, row.CreditPaise);
    }

    [Fact]
    public void Credit_notes_appear_on_the_customer_statement()
    {
        var (_, invoice) = Sold();
        var creditNote = _returns.Create(Draft(invoice, 1, SalesReturnSettlement.UdhaarAdjustment));

        var statement = _payments.Statement(invoice.CustomerId!.Value);

        Assert.Contains(statement, row => row.Description == $"Credit note {creditNote.Number}");
        Assert.Equal(invoice.GrandTotalPaise - creditNote.TotalPaise, statement[^1].BalancePaise);
    }
}
