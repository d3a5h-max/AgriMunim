using AgriMunim.Core.Domain;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class ReportReconciliationTests : IDisposable
{
    private readonly TestShop _shop = new();

    public void Dispose() => _shop.Dispose();

    private sealed record Seed(
        long SupplierA,
        long SupplierB,
        long RetailCustomer,
        long WholesaleCustomer,
        Dictionary<long, long> LatestPrice,
        Dictionary<long, decimal> PurchasedQuantity,
        Dictionary<long, decimal> SoldQuantity,
        IReadOnlyList<AgriMunim.Core.Domain.Invoice> Invoices,
        IReadOnlyList<AgriMunim.Core.Domain.Purchase> Purchases,
        long BusinessExpenses,
        long PersonalWithdrawal,
        DateOnly From,
        DateOnly To);

    private Seed SeedShop()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = today.AddDays(-20);

        var supplierA = _shop.AddSupplier("Agri Inputs");
        var supplierB = _shop.AddSupplier("Kisan Seeds");
        var retail = _shop.AddCustomer("Retail Farmer", "Retail");
        var wholesale = _shop.AddCustomer("Wholesale Trader", "Wholesale");

        var p1 = _shop.AddProduct("Urea 45kg", 10_000, 15_000, minimumStock: 5);
        var p2 = _shop.AddProduct("Hybrid Seeds", 20_000, 25_000);
        var p3 = _shop.AddProduct("Pesticide 1L", 5_000, 8_000, minimumStock: 10);
        var p4 = _shop.AddProduct("Fertilizer Bag", 7_000, 10_000);

        var purchases = new List<AgriMunim.Core.Domain.Purchase>
        {
            _shop.Buy(supplierA, p1, 20, 10_000, from, paidPaise: 50_000, batchNumber: "P1-A"),
            _shop.Buy(supplierB, p2, 10, 20_000, from.AddDays(1), paidPaise: 0, batchNumber: "P2-A"),
            _shop.Buy(supplierA, p3, 10, 5_000, from.AddDays(1), paidPaise: 0, batchNumber: "P3-A"),
            _shop.Buy(supplierA, p4, 4, 7_000, from.AddDays(2), paidPaise: 0, batchNumber: "P4-EXP", expiry: today.AddDays(-1)),
            _shop.Buy(supplierA, p4, 6, 7_000, from.AddDays(3), paidPaise: 0, batchNumber: "P4-NEAR", expiry: today.AddDays(10)),
            _shop.Buy(supplierA, p1, 10, 12_000, from.AddDays(5), paidPaise: 0, batchNumber: "P1-B")
        };

        var invoices = new List<AgriMunim.Core.Domain.Invoice>
        {
            _shop.Bill(
                retail,
                "Retail Farmer",
                from.AddDays(8),
                new[]
                {
                    new BillLineRequest(p1, 3, 15_000, 0),
                    new BillLineRequest(p2, 1, 25_000, 0)
                },
                paidPaise: 0,
                payments: Array.Empty<BillPayment>(),
                mode: PaymentMode.Cash,
                dueDate: from.AddDays(8)),
            _shop.Bill(
                wholesale,
                "Wholesale Trader",
                from.AddDays(10),
                new[] { new BillLineRequest(p1, 2, 14_000, 0) },
                paidPaise: 5_000,
                payments: new[] { new BillPayment(CollectionMode.Cash, 5_000) },
                dueDate: today.AddDays(-15)),
            _shop.Bill(
                retail,
                "Retail Farmer",
                today.AddDays(-1),
                new[] { new BillLineRequest(p3, 2, 8_000, 0) },
                paidPaise: 0,
                mode: PaymentMode.Udhaar,
                dueDate: today.AddDays(10))
        };

        // The first bill is fully settled after billing, so its balance is zero but it is still a cash movement.
        var first = invoices[0];
        _shop.Payments.Save(new AgriMunim.Data.RepaymentDraft
        {
            CustomerId = retail,
            CustomerName = "Retail Farmer",
            Date = from.AddDays(9),
            AmountPaise = first.GrandTotalPaise,
            Mode = CollectionMode.Cash,
            FinancialYearLabel = TestShop.FinancialYear,
            Allocations = new[]
            {
                new AgriMunim.Core.Domain.PaymentAllocation
                {
                    InvoiceId = first.Id,
                    AmountPaise = first.GrandTotalPaise
                }
            }
        });

        _shop.Repay(wholesale, "Wholesale Trader", today.AddDays(-1), 3_000, CollectionMode.Cash);

        // The invoice objects were captured before the repayments, so re-read the ledger's current paid figures.
        for (var index = 0; index < invoices.Count; index++)
        {
            invoices[index] = _shop.Billing.Get(invoices[index].Id)!;
        }

        var rent = _shop.CategoryId("Rent");
        var fuel = _shop.CategoryId("Fuel");
        var personal = _shop.CategoryId("Personal Withdrawal");
        _shop.AddExpense(rent, today.AddDays(-2), 5_000, CollectionMode.Cash);
        _shop.AddExpense(fuel, today.AddDays(-1), 2_000, CollectionMode.Upi);
        _shop.AddExpense(personal, today, 4_000, CollectionMode.Cash);

        var latest = new Dictionary<long, long> { [p1] = 12_000, [p2] = 20_000, [p3] = 5_000, [p4] = 7_000 };
        var purchased = new Dictionary<long, decimal> { [p1] = 30, [p2] = 10, [p3] = 10, [p4] = 10 };
        var sold = new Dictionary<long, decimal> { [p1] = 5, [p2] = 1, [p3] = 2, [p4] = 0 };

        return new Seed(
            supplierA,
            supplierB,
            retail,
            wholesale,
            latest,
            purchased,
            sold,
            invoices,
            purchases,
            7_000,
            4_000,
            from,
            today);
    }

    [Fact]
    public void Sales_report_reconciles_to_invoices_by_day_channel_and_method()
    {
        var seed = SeedShop();
        var report = _shop.Reports.Sales(seed.From, seed.To);

        Assert.Equal(seed.Invoices.Count, report.InvoiceCount);
        Assert.Equal(seed.Invoices.Sum(invoice => invoice.SubTotalPaise), report.GrossPaise);
        Assert.Equal(seed.Invoices.Sum(invoice => invoice.DiscountPaise), report.DiscountPaise);
        Assert.Equal(seed.Invoices.Sum(invoice => invoice.TaxablePaise), report.TaxablePaise);
        Assert.Equal(seed.Invoices.Sum(invoice => invoice.TaxPaise), report.GstPaise);
        Assert.Equal(seed.Invoices.Sum(invoice => invoice.RoundOffPaise), report.RoundOffPaise);
        Assert.Equal(seed.Invoices.Sum(invoice => invoice.GrandTotalPaise), report.NetPaise);
        Assert.Equal(seed.Invoices.Sum(invoice => invoice.PaidPaise), report.PaidPaise);
        Assert.Equal(report.NetPaise - report.PaidPaise, report.OutstandingPaise);
        Assert.Equal(report.NetPaise, report.ByDay.Sum(row => row.NetPaise));
        Assert.Equal(report.GstPaise, report.ByDay.Sum(row => row.GstPaise));
        Assert.Equal(report.NetPaise, report.ByChannel.Sum(row => row.NetPaise));
        Assert.Equal(report.PaidPaise, report.ByPaymentMethod.Sum(row => row.AmountPaise));
        Assert.Contains(report.ByChannel, row => row.Channel == "Wholesale" && row.InvoiceCount == 1);
        Assert.Equal(
            seed.Invoices.Single(invoice => invoice.CustomerName == "Wholesale Trader").GrandTotalPaise,
            report.ByChannel.Single(row => row.Channel == "Wholesale").NetPaise);
    }

    [Fact]
    public void Product_report_uses_latest_purchase_price_for_cost_and_profit()
    {
        var seed = SeedShop();
        var report = _shop.Reports.Products(seed.From, seed.To);

        Assert.NotEmpty(report.Rows);
        foreach (var productId in seed.LatestPrice.Keys.Where(id => seed.SoldQuantity[id] > 0))
        {
            var row = report.Rows.Single(candidate => candidate.ProductId == productId);
            var expectedCost = (long)Math.Round(seed.SoldQuantity[productId] * seed.LatestPrice[productId], MidpointRounding.AwayFromZero);

            Assert.Equal(seed.SoldQuantity[productId], row.Quantity);
            Assert.Equal(seed.LatestPrice[productId], row.LatestPurchasePricePaise);
            Assert.Equal(expectedCost, row.CostPaise);
            Assert.Equal(row.SalesValuePaise - expectedCost, row.ProfitPaise);
        }

        Assert.Equal(report.Rows.Sum(row => row.SalesValuePaise), report.SalesValuePaise);
        Assert.Equal(report.Rows.Sum(row => row.CostPaise), report.CostPaise);
        Assert.Equal(report.SalesValuePaise - report.CostPaise, report.ProfitPaise);
    }

    [Fact]
    public void Stock_report_quantities_valuation_low_stock_and_expiry_reconcile()
    {
        var seed = SeedShop();
        var report = _shop.Reports.Stock(seed.To);

        var expectedValuation = seed.LatestPrice.Keys.Sum(productId =>
        {
            var quantity = seed.PurchasedQuantity[productId] - seed.SoldQuantity[productId];
            return (long)Math.Round(quantity * seed.LatestPrice[productId], MidpointRounding.AwayFromZero);
        });

        Assert.Equal(expectedValuation, report.TotalValuationPaise);
        Assert.Equal(report.Rows.Sum(row => row.ValuationPaise), report.TotalValuationPaise);

        foreach (var productId in seed.LatestPrice.Keys)
        {
            var row = report.Rows.Single(candidate => candidate.ProductId == productId);
            var expectedQuantity = seed.PurchasedQuantity[productId] - seed.SoldQuantity[productId];
            Assert.Equal(expectedQuantity, row.Quantity);
            Assert.Equal(seed.LatestPrice[productId], row.LatestPurchasePricePaise);
            Assert.Equal(
                (long)Math.Round(expectedQuantity * seed.LatestPrice[productId], MidpointRounding.AwayFromZero),
                row.ValuationPaise);
        }

        var fertilizer = report.Rows.Single(row => row.Name == "Fertilizer Bag");
        Assert.Equal(4m, fertilizer.ExpiredQuantity);
        Assert.Equal(6m, fertilizer.NearExpiryQuantity);
        Assert.Contains(report.Expired, row => row.ProductId == fertilizer.ProductId);
        Assert.Contains(report.NearExpiry, row => row.ProductId == fertilizer.ProductId);
        Assert.Contains(report.LowStock, row => row.Name == "Pesticide 1L");
    }

    [Fact]
    public void Customer_and_udhaar_reports_reconcile_to_outstanding_invoices()
    {
        var seed = SeedShop();
        var asOf = seed.To;
        var customers = _shop.Reports.Customers(seed.From, asOf, asOf);
        var udhaar = _shop.Reports.Udhaar(asOf);

        var expectedOutstanding = seed.Invoices
            .Where(invoice => invoice.InvoiceDate <= asOf)
            .Sum(invoice => invoice.BalancePaise);

        Assert.Equal(seed.Invoices.Sum(invoice => invoice.GrandTotalPaise), customers.SalesPaise);
        Assert.Equal(expectedOutstanding, customers.OutstandingPaise);
        Assert.Equal(expectedOutstanding, customers.Rows.Sum(row => row.OutstandingPaise));
        Assert.True(customers.OverduePaise > 0);

        var wholesale = customers.Rows.Single(row => row.CustomerId == seed.WholesaleCustomer);
        var wholesaleInvoice = seed.Invoices.Single(invoice => invoice.CustomerName == "Wholesale Trader");
        Assert.Equal(wholesaleInvoice.BalancePaise, wholesale.OutstandingPaise);
        Assert.Equal(wholesaleInvoice.BalancePaise, wholesale.OverduePaise);
        Assert.Equal(15, wholesale.OverdueDays);

        Assert.Equal(expectedOutstanding, udhaar.TotalOutstandingPaise);
        Assert.Equal(udhaar.TotalOutstandingPaise, udhaar.Buckets.Sum(bucket => bucket.AmountPaise));
        Assert.Equal(new[] { "0-15", "16-30", "31-60", "60+" }, udhaar.Buckets.Select(bucket => bucket.Label));
        Assert.Equal(udhaar.TotalOutstandingPaise, udhaar.Invoices.Sum(invoice => invoice.BalancePaise));
        Assert.Equal(wholesaleInvoice.BalancePaise, udhaar.Invoices.Single(invoice => invoice.InvoiceId == wholesaleInvoice.Id).BalancePaise);
    }

    [Fact]
    public void Purchase_and_supplier_reports_reconcile_to_purchase_ledger()
    {
        var seed = SeedShop();
        var purchases = _shop.Reports.Purchases(seed.From, seed.To);
        var suppliers = _shop.Reports.Suppliers(seed.From, seed.To);

        Assert.Equal(seed.Purchases.Count, purchases.PurchaseCount);
        Assert.Equal(seed.Purchases.Sum(purchase => purchase.SubTotalPaise), purchases.GrossPaise);
        Assert.Equal(
            seed.Purchases.Sum(purchase => purchase.Lines.Sum(line => line.TaxablePaise)),
            purchases.TaxablePaise);
        Assert.Equal(seed.Purchases.Sum(purchase => purchase.TaxPaise), purchases.InputGstPaise);
        Assert.Equal(seed.Purchases.Sum(purchase => purchase.GrandTotalPaise), purchases.NetPaise);
        Assert.Equal(seed.Purchases.Sum(purchase => purchase.PaidPaise), purchases.PaidPaise);
        Assert.Equal(purchases.NetPaise, purchases.ByDay.Sum(row => row.NetPaise));
        Assert.Equal(purchases.NetPaise, purchases.BySupplier.Sum(row => row.NetPaise));
        Assert.Equal(purchases.NetPaise - purchases.PaidPaise, purchases.OutstandingPaise);

        Assert.Equal(purchases.NetPaise, suppliers.PurchasesPaise);
        Assert.Equal(purchases.PaidPaise, suppliers.PaidPaise);
        Assert.Equal(suppliers.Rows.Sum(row => row.PurchasesPaise), suppliers.PurchasesPaise);
        Assert.Equal(suppliers.Rows.Sum(row => row.PaidPaise), suppliers.PaidPaise);
        Assert.Equal(suppliers.Rows.Sum(row => row.OutstandingPaise), suppliers.OutstandingPaise);

        var supplierA = suppliers.Rows.Single(row => row.SupplierId == seed.SupplierA);
        var expectedPurchases = seed.Purchases
            .Where(purchase => purchase.SupplierId == seed.SupplierA)
            .Sum(purchase => purchase.GrandTotalPaise);
        Assert.Equal(expectedPurchases, supplierA.PurchasesPaise);
        Assert.Equal(expectedPurchases - supplierA.PaidPaise, supplierA.OutstandingPaise);
    }

    [Fact]
    public void Expense_report_separates_business_expenses_from_personal_withdrawals()
    {
        var seed = SeedShop();
        var report = _shop.Reports.Expenses(seed.From, seed.To);

        Assert.Equal(seed.BusinessExpenses, report.BusinessTotalPaise);
        Assert.Equal(seed.PersonalWithdrawal, report.PersonalWithdrawalPaise);
        Assert.Equal(seed.BusinessExpenses + seed.PersonalWithdrawal, report.TotalOutflowPaise);
        Assert.Equal(report.BusinessTotalPaise, report.ByCategory.Where(row => !row.IsPersonalWithdrawal).Sum(row => row.AmountPaise));
        Assert.Equal(report.BusinessTotalPaise + report.PersonalWithdrawalPaise,
            report.ByCategory.Sum(row => row.AmountPaise));
        Assert.Equal(report.TotalOutflowPaise, report.ByDay.Sum(row => row.BusinessPaise + row.PersonalPaise));
        Assert.Equal(report.TotalOutflowPaise, report.ByPaymentMethod.Sum(row => row.AmountPaise));
    }

    [Fact]
    public void Profit_report_is_revenue_minus_latest_price_cogs_minus_business_expenses()
    {
        var seed = SeedShop();
        var sales = _shop.Reports.Sales(seed.From, seed.To);
        var products = _shop.Reports.Products(seed.From, seed.To);
        var report = _shop.Reports.Profit(seed.From, seed.To);

        Assert.Equal(sales.TaxablePaise, report.RevenuePaise);
        Assert.Equal(products.CostPaise, report.CogsPaise);
        Assert.Equal(seed.BusinessExpenses, report.BusinessExpensePaise);
        Assert.Equal(report.RevenuePaise - report.CogsPaise, report.GrossProfitPaise);
        Assert.Equal(report.GrossProfitPaise - report.BusinessExpensePaise, report.NetProfitPaise);
        Assert.Equal("Latest purchase price", report.CostingMethod);
    }
}
