using AgriMunim.Core.Domain;
using AgriMunim.Core.Purchases;
using AgriMunim.Data;
using AgriMunim.Data.Reports;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Tests;

/// <summary>Temporary real SQLite shop used by the Phase 6 tests. Every row goes through the real repositories.</summary>
public sealed class TestShop : IDisposable
{
    public const string FinancialYear = "2026-27";

    public TestShop()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"agrimunim-phase6-{Guid.NewGuid():N}.db");
        Database = new AppDatabase(Path);
        Database.Migrate();

        Billing = new BillingRepository(Database);
        Purchases = new PurchaseRepository(Database);
        Payments = new PaymentRepository(Database);
        Products = new ProductRepository(Database);
        Customers = new CustomerRepository(Database);
        Suppliers = new SupplierRepository(Database);
        Expenses = new ExpenseRepository(Database);
        Cash = new CashPositionRepository(Database);
        Reports = new ReportRepository(Database);

        new BusinessRepository(Database).Save(new BusinessProfile
        {
            ShopName = "Shree Agri Seva",
            OwnerName = "Owner",
            AddressLine1 = "Main Road",
            City = "Pune",
            StateCode = 27,
            PinCode = "411001",
            MobileNumber = "9999999999",
            FinancialYear = FinancialYear
        });
    }

    public string Path { get; }
    public AppDatabase Database { get; }
    public BillingRepository Billing { get; }
    public PurchaseRepository Purchases { get; }
    public PaymentRepository Payments { get; }
    public ProductRepository Products { get; }
    public CustomerRepository Customers { get; }
    public SupplierRepository Suppliers { get; }
    public ExpenseRepository Expenses { get; }
    public CashPositionRepository Cash { get; }
    public ReportRepository Reports { get; }

    public long AddProduct(string name, long purchasePricePaise, long sellingPricePaise, decimal minimumStock = 0, decimal gstRate = 18m)
    {
        var product = new Product
        {
            Name = name,
            Brand = "Test",
            Category = "Seed",
            Unit = MeasurementUnit.Packet,
            GstRatePercent = gstRate,
            MrpPaise = sellingPricePaise,
            PurchasePricePaise = purchasePricePaise,
            SellingPricePaise = sellingPricePaise,
            MinimumStock = minimumStock,
            RequiresBatch = true,
            IsActive = true
        };
        return Products.Add(product);
    }

    public long AddSupplier(string name) => Suppliers.Add(new Supplier
    {
        Name = name,
        Mobile = "8888888888",
        City = "Pune",
        StateCode = 27
    });

    public long AddCustomer(string name, string category = "Retail") => Customers.Add(new Customer
    {
        Name = name,
        Mobile = "7777777777",
        Village = "Village",
        Category = category
    });

    public Purchase Buy(
        long supplierId,
        long productId,
        decimal quantity,
        long ratePaise,
        DateOnly date,
        long paidPaise = 0,
        DateOnly? expiry = null,
        string batchNumber = "B1")
    {
        return Purchases.Save(new PurchaseDraft
        {
            SupplierId = supplierId,
            SupplierInvoiceNumber = "SUP-" + Guid.NewGuid().ToString("N")[..6],
            Date = date,
            FinancialYearLabel = FinancialYear,
            PaidPaise = paidPaise,
            Lines = new[]
            {
                new PurchaseDraftLine(
                    productId,
                    "Item",
                    quantity,
                    quantity,
                    batchNumber,
                    expiry,
                    ratePaise,
                    18m)
            }
        });
    }

    public Invoice Bill(
        long? customerId,
        string customerName,
        DateOnly date,
        IReadOnlyList<BillLineRequest> lines,
        long paidPaise,
        PaymentMode mode = PaymentMode.Cash,
        IReadOnlyList<BillPayment>? payments = null,
        DateOnly? dueDate = null)
    {
        return Billing.Save(new InvoiceDraft
        {
            Date = date,
            CustomerId = customerId,
            CustomerName = customerName,
            Prefix = "SAA",
            FinancialYearLabel = FinancialYear,
            PaymentMode = mode,
            PaidPaise = paidPaise,
            Payments = payments ?? Array.Empty<BillPayment>(),
            DueDate = dueDate,
            Lines = lines
        });
    }

    public Payment Repay(long customerId, string customerName, DateOnly date, long amountPaise, CollectionMode mode = CollectionMode.Cash)
    {
        return Payments.Save(new RepaymentDraft
        {
            CustomerId = customerId,
            CustomerName = customerName,
            Date = date,
            AmountPaise = amountPaise,
            Mode = mode,
            FinancialYearLabel = FinancialYear
        });
    }

    public SupplierPayment PaySupplier(long supplierId, string supplierName, DateOnly date, long amountPaise, CollectionMode mode = CollectionMode.Cash)
    {
        return Purchases.Pay(new SupplierPaymentDraft
        {
            SupplierId = supplierId,
            SupplierName = supplierName,
            Date = date,
            AmountPaise = amountPaise,
            Mode = mode,
            FinancialYearLabel = FinancialYear
        });
    }

    public Expense AddExpense(long categoryId, DateOnly date, long amountPaise, CollectionMode mode = CollectionMode.Cash, string? description = null) =>
        Expenses.Add(new ExpenseDraft
        {
            CategoryId = categoryId,
            Date = date,
            AmountPaise = amountPaise,
            PaymentMethod = mode,
            Description = description
        });

    public long CategoryId(string name) =>
        Expenses.Categories().Single(category => string.Equals(category.Name, name, StringComparison.OrdinalIgnoreCase)).Id;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try
            {
                if (File.Exists(Path + suffix))
                {
                    File.Delete(Path + suffix);
                }
            }
            catch (IOException)
            {
                // Best effort cleanup of the temp file.
            }
        }
    }
}
