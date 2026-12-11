using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class BillingRepositoryTests : IDisposable
{
    private readonly string _path;
    private readonly AppDatabase _database;
    private readonly ProductRepository _products;
    private readonly BillingRepository _billing;

    public BillingRepositoryTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"agrimunim-billing-{Guid.NewGuid():N}.db");
        _database = new AppDatabase(_path);
        _database.Migrate();
        _products = new ProductRepository(_database);
        _billing = new BillingRepository(_database);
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

    private long AddProduct(decimal gstRate = 18m, string name = "Chlorpyriphos 20% EC")
    {
        return _products.Add(new Product
        {
            Name = name,
            Brand = "Test",
            Category = "Pesticide",
            Unit = MeasurementUnit.Bottle,
            GstRatePercent = gstRate,
            MrpPaise = 45_000,
            SellingPricePaise = 40_000
        });
    }

    private InvoiceDraft Draft(long productId, decimal quantity, int serial = 1) => new()
    {
        Date = new DateOnly(2026, 11, 28),
        FinancialYearLabel = "2026-27",
        Prefix = "SAA",
        CustomerName = "Ramesh Patil",
        Lines = new[] { new BillLineRequest(productId, quantity, 40_000, 0) }
    };

    [Fact]
    public void Sale_saves_invoice_lines_and_deducts_stock()
    {
        var productId = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "A1", Quantity = 10 });

        var invoice = _billing.Save(Draft(productId, 3));

        Assert.Equal("SAA/2026-27/0001", invoice.Number);
        Assert.Single(invoice.Lines);
        Assert.Equal(3m, invoice.Lines[0].Quantity);
        Assert.Equal(7m, _products.TotalStock(productId));
        Assert.Equal(120_000, invoice.TaxablePaise);
        Assert.Equal(21_600, invoice.TaxPaise);
        Assert.Equal(141_600, invoice.GrandTotalPaise);
        Assert.Equal(0, invoice.RoundOffPaise);
    }

    [Fact]
    public void Sale_uses_fefo_across_batches()
    {
        var productId = AddProduct();
        var later = _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "LATE", Quantity = 5, ExpiryDate = new DateOnly(2028, 1, 1) });
        var sooner = _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "SOON", Quantity = 4, ExpiryDate = new DateOnly(2027, 1, 1) });

        var invoice = _billing.Save(Draft(productId, 6));

        Assert.Equal(2, invoice.Lines.Count);
        Assert.Equal("SOON", invoice.Lines[0].BatchNumber);
        Assert.Equal(4m, invoice.Lines[0].Quantity);
        Assert.Equal("LATE", invoice.Lines[1].BatchNumber);
        Assert.Equal(2m, invoice.Lines[1].Quantity);
        Assert.Equal(0m, _products.Batches(productId).First(b => b.Id == sooner).Quantity);
        Assert.Equal(3m, _products.Batches(productId).First(b => b.Id == later).Quantity);
    }

    [Fact]
    public void Expired_batches_are_never_billed()
    {
        var productId = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "OLD", Quantity = 10, ExpiryDate = DateOnly.FromDateTime(DateTime.Today.AddDays(-1)) });
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "NEW", Quantity = 2, ExpiryDate = DateOnly.FromDateTime(DateTime.Today.AddDays(300)) });

        var invoice = _billing.Save(Draft(productId, 2));

        Assert.Equal("NEW", invoice.Lines[0].BatchNumber);
        Assert.Equal(10m, _products.Batches(productId).First(b => b.BatchNumber == "OLD").Quantity);
    }

    [Fact]
    public void Selling_more_than_saleable_stock_is_refused_and_nothing_is_saved()
    {
        var productId = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "A1", Quantity = 2 });

        Assert.Throws<InvalidOperationException>(() => _billing.Save(Draft(productId, 3)));

        Assert.Equal(2m, _products.TotalStock(productId));
        Assert.Empty(_billing.Recent());
    }

    [Fact]
    public void Numbers_are_sequential_and_never_reused_after_cancel()
    {
        var productId = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "A1", Quantity = 20 });

        var first = _billing.Save(Draft(productId, 1));
        var second = _billing.Save(Draft(productId, 1));
        _billing.Cancel(second.Id, "Customer changed the order");
        var third = _billing.Save(Draft(productId, 1));

        Assert.Equal("SAA/2026-27/0001", first.Number);
        Assert.Equal("SAA/2026-27/0002", second.Number);
        Assert.Equal("SAA/2026-27/0003", third.Number);
        Assert.Equal(InvoiceStatus.Cancelled, _billing.Get(second.Id)!.Status);
    }

    [Fact]
    public void Each_financial_year_has_its_own_sequence()
    {
        var productId = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "A1", Quantity = 20 });

        var fy26 = _billing.Save(Draft(productId, 1));
        var fy27 = _billing.Save(new InvoiceDraft
        {
            Date = new DateOnly(2027, 5, 1),
            FinancialYearLabel = "2027-28",
            Prefix = "SAA",
            Lines = new[] { new BillLineRequest(productId, 1, 40_000, 0) }
        });

        Assert.Equal("SAA/2026-27/0001", fy26.Number);
        Assert.Equal("SAA/2027-28/0001", fy27.Number);
    }

    [Fact]
    public void Cancel_restores_stock_and_logs_the_return()
    {
        var productId = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "A1", Quantity = 10 });
        var invoice = _billing.Save(Draft(productId, 4));

        _billing.Cancel(invoice.Id, "Wrong customer");

        Assert.Equal(10m, _products.TotalStock(productId));
        var stored = _billing.Get(invoice.Id)!;
        Assert.Equal(InvoiceStatus.Cancelled, stored.Status);
        Assert.Contains("Wrong customer", stored.CancelReason);
    }

    [Fact]
    public void Cancelling_twice_is_refused()
    {
        var productId = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "A1", Quantity = 10 });
        var invoice = _billing.Save(Draft(productId, 1));

        _billing.Cancel(invoice.Id, "First");
        Assert.Throws<InvalidOperationException>(() => _billing.Cancel(invoice.Id, "Second"));
    }

    [Fact]
    public void Udhaar_sale_records_the_unpaid_balance()
    {
        var productId = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "A1", Quantity = 10 });

        var invoice = _billing.Save(new InvoiceDraft
        {
            FinancialYearLabel = "2026-27",
            Prefix = "SAA",
            PaymentMode = PaymentMode.Udhaar,
            PaidPaise = 0,
            Lines = new[] { new BillLineRequest(productId, 1, 40_000, 0) }
        });

        var summary = _billing.Recent().Single();
        Assert.Equal(PaymentMode.Udhaar, summary.PaymentMode);
        Assert.Equal(invoice.GrandTotalPaise, summary.BalancePaise);
    }

    [Fact]
    public void Round_off_is_printed_and_adds_up()
    {
        var productId = AddProduct(gstRate: 12m, name: "Seed pack");
        _products.AddBatch(new ProductBatch { ProductId = productId, BatchNumber = "S1", Quantity = 10 });

        var invoice = _billing.Save(new InvoiceDraft
        {
            FinancialYearLabel = "2026-27",
            Lines = new[] { new BillLineRequest(productId, 1, 9_999, 0) }
        });

        Assert.Equal(1, invoice.RoundOffPaise);
        Assert.Equal(invoice.TaxablePaise + invoice.TaxPaise + invoice.RoundOffPaise, invoice.GrandTotalPaise);
    }

    [Fact]
    public void Empty_invoice_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => _billing.Save(new InvoiceDraft()));
    }
}

public sealed class CustomerRepositoryTests : IDisposable
{
    private readonly string _path;
    private readonly AppDatabase _database;
    private readonly CustomerRepository _customers;

    public CustomerRepositoryTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"agrimunim-customers-{Guid.NewGuid():N}.db");
        _database = new AppDatabase(_path);
        _database.Migrate();
        _customers = new CustomerRepository(_database);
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

    [Fact]
    public void Customer_round_trips()
    {
        var id = _customers.Add(new Customer { Name = "Ramesh Patil", Mobile = "9876543210", Village = "Malegaon", Category = "Farmer" });

        var stored = _customers.Get(id);
        Assert.NotNull(stored);
        Assert.Equal("Ramesh Patil", stored.Name);
        Assert.Equal("Malegaon", stored.Village);
        Assert.True(stored.IsActive);
    }

    [Fact]
    public void Search_matches_name_mobile_and_village()
    {
        _customers.Add(new Customer { Name = "Ramesh Patil", Mobile = "9876543210", Village = "Malegaon" });
        _customers.Add(new Customer { Name = "Suresh Jadhav", Mobile = "9000011111", Village = "Baramati" });

        Assert.Single(_customers.List("ramesh"));
        Assert.Single(_customers.List("9000011111"));
        Assert.Single(_customers.List("malegaon"));
        Assert.Empty(_customers.List("nobody"));
    }

    [Fact]
    public void Update_changes_the_record()
    {
        var id = _customers.Add(new Customer { Name = "Old" });
        var customer = _customers.Get(id)!;
        customer.Name = "New";
        customer.Village = "Kothale";
        _customers.Update(customer);

        Assert.Equal("New", _customers.Get(id)!.Name);
        Assert.Equal("Kothale", _customers.Get(id)!.Village);
    }
}
