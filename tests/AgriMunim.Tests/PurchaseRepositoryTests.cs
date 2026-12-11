using AgriMunim.Core.Domain;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class PurchaseRepositoryTests : IDisposable
{
    private readonly string _path;
    private readonly AppDatabase _database;
    private readonly SupplierRepository _suppliers;
    private readonly ProductRepository _products;
    private readonly PurchaseRepository _purchases;
    private readonly long _supplierId;
    private readonly long _productId;

    private static readonly DateOnly Today = new(2026, 11, 29);

    public PurchaseRepositoryTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"agrimunim-purchases-{Guid.NewGuid():N}.db");
        _database = new AppDatabase(_path);
        _database.Migrate();
        _suppliers = new SupplierRepository(_database);
        _products = new ProductRepository(_database);
        _purchases = new PurchaseRepository(_database);

        _supplierId = _suppliers.Add(new Supplier { Name = "Kisan Agro Agency", Mobile = "9822011111", StateCode = 27 });
        _productId = _products.Add(new Product
        {
            Name = "DAP 50 kg",
            Unit = MeasurementUnit.Bag,
            GstRatePercent = 5m,
            MrpPaise = 140_000,
            SellingPricePaise = 135_000,
            PurchasePricePaise = 120_000,
            RequiresBatch = true
        });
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

    private Purchase Buy(decimal quantity, int day = 29, long paidPaise = 0, long ratePaise = 120_000, decimal gst = 5m,
        string batch = "DAP-1", DateOnly? expiry = null, long? orderId = null)
    {
        var draft = new PurchaseDraft
        {
            SupplierId = _supplierId,
            SupplierInvoiceNumber = $"KA-{day}",
            Date = new DateOnly(2026, 11, day),
            FinancialYearLabel = "2026-27",
            PaidPaise = paidPaise,
            PurchaseOrderId = orderId,
            Lines = new[]
            {
                new Core.Purchases.PurchaseDraftLine(_productId, "DAP 50 kg", quantity, quantity, batch, expiry, ratePaise, gst)
            }
        };
        return _purchases.Save(draft);
    }

    [Fact]
    public void Purchase_receives_stock_into_a_new_batch()
    {
        var purchase = Buy(4);

        Assert.Equal("PUR/2026-27/0001", purchase.Number);
        Assert.Equal(4m, _products.TotalStock(_productId));
        var batches = _products.Batches(_productId);
        Assert.Single(batches);
        Assert.Equal("DAP-1", batches[0].BatchNumber);
    }

    [Fact]
    public void Purchase_totals_add_input_gst_and_round_to_the_rupee()
    {
        // 4 x 1200.00 = 4800.00, then 5% input GST = 240.00
        var purchase = Buy(4);

        Assert.Equal(480_000, purchase.SubTotalPaise);
        Assert.Equal(24_000, purchase.TaxPaise);
        Assert.Equal(504_000, purchase.GrandTotalPaise);
        Assert.Equal(0, purchase.PaidPaise);
        Assert.Equal(504_000, purchase.BalancePaise);
    }

    [Fact]
    public void Purchase_numbers_increase_per_financial_year()
    {
        var first = Buy(1);
        var second = Buy(2);

        Assert.Equal("PUR/2026-27/0001", first.Number);
        Assert.Equal("PUR/2026-27/0002", second.Number);
    }

    [Fact]
    public void Money_paid_with_the_purchase_reduces_the_balance()
    {
        var purchase = Buy(1, paidPaise: 60_000);

        Assert.Equal(60_000, purchase.PaidPaise);
        Assert.Equal(66_000, purchase.BalancePaise);
        Assert.Single(_purchases.PaymentHistory(_supplierId));
        Assert.Equal(66_000, _suppliers.TotalOutstanding(_supplierId));
    }

    [Fact]
    public void Supplier_payment_settles_the_oldest_purchase()
    {
        Buy(1, day: 10);
        Buy(1, day: 12);

        var payment = _purchases.Pay(new SupplierPaymentDraft
        {
            SupplierId = _supplierId,
            SupplierName = "Kisan Agro Agency",
            Date = Today,
            AmountPaise = 126_000,
            FinancialYearLabel = "2026-27"
        });

        Assert.Equal("SPAY/2026-27/0001", payment.ReceiptNumber);
        Assert.Single(payment.Allocations);
        Assert.Equal(126_000, _suppliers.TotalOutstanding(_supplierId));
    }

    [Fact]
    public void Supplier_payment_above_the_balance_is_refused()
    {
        Buy(1);

        var error = Assert.Throws<InvalidOperationException>(() => _purchases.Pay(new SupplierPaymentDraft
        {
            SupplierId = _supplierId,
            Date = Today,
            AmountPaise = 999_999,
            FinancialYearLabel = "2026-27"
        }));

        Assert.Contains("outstanding", error.Message);
    }

    [Fact]
    public void Duplicate_supplier_payment_is_refused()
    {
        Buy(2);
        var token = Guid.NewGuid();
        var draft = new SupplierPaymentDraft
        {
            SupplierId = _supplierId,
            Date = Today,
            AmountPaise = 10_000,
            FinancialYearLabel = "2026-27",
            ClientToken = token
        };

        _purchases.Pay(draft);

        Assert.Throws<InvalidOperationException>(() => _purchases.Pay(draft with { ClientToken = token }));
        Assert.Single(_purchases.PaymentHistory(_supplierId));
    }

    [Fact]
    public void Price_history_lists_what_was_paid_before()
    {
        Buy(1, day: 10, ratePaise: 118_000);
        Buy(1, day: 20, ratePaise: 121_000);

        var history = _purchases.PriceHistory(_productId);

        Assert.Equal(2, history.Count);
        Assert.Equal(121_000, history[0].RatePaise);
        Assert.Equal("Kisan Agro Agency", history[0].SupplierName);
    }

    [Fact]
    public void Order_receiving_updates_quantities_and_closes_when_complete()
    {
        var orderId = _purchases.CreateOrder(new PurchaseOrderDraft
        {
            SupplierId = _supplierId,
            OrderDate = Today,
            FinancialYearLabel = "2026-27",
            Lines = new[] { new PurchaseOrderLineDraft(_productId, "DAP 50 kg", 10, 120_000, 5m) }
        });

        var draft = new PurchaseDraft
        {
            SupplierId = _supplierId,
            Date = Today,
            FinancialYearLabel = "2026-27",
            PurchaseOrderId = orderId,
            Lines = new[] { new Core.Purchases.PurchaseDraftLine(_productId, "DAP 50 kg", 10, 4, "DAP-A", null, 120_000, 5m) }
        };
        _purchases.Save(draft);

        var half = _purchases.GetOrder(orderId)!;
        Assert.Equal(4m, half.Lines[0].QuantityReceived);
        Assert.Equal(PurchaseOrderStatus.Open, half.Status);

        _purchases.Save(draft with
        {
            Lines = new[] { new Core.Purchases.PurchaseDraftLine(_productId, "DAP 50 kg", 10, 6, "DAP-B", null, 120_000, 5m) }
        });

        var done = _purchases.GetOrder(orderId)!;
        Assert.Equal(10m, done.Lines[0].QuantityReceived);
        Assert.Equal(PurchaseOrderStatus.Received, done.Status);
        Assert.Equal(10m, _products.TotalStock(_productId));
    }

    [Fact]
    public void Partial_receiving_leaves_the_rest_on_the_order()
    {
        var orderId = _purchases.CreateOrder(new PurchaseOrderDraft
        {
            SupplierId = _supplierId,
            OrderDate = Today,
            FinancialYearLabel = "2026-27",
            Lines = new[] { new PurchaseOrderLineDraft(_productId, "DAP 50 kg", 5, 120_000, 5m) }
        });

        _purchases.Save(new PurchaseDraft
        {
            SupplierId = _supplierId,
            Date = Today,
            FinancialYearLabel = "2026-27",
            PurchaseOrderId = orderId,
            Lines = new[] { new Core.Purchases.PurchaseDraftLine(_productId, "DAP 50 kg", 5, 2, "DAP-A", null, 120_000, 5m) }
        });

        Assert.Equal(3m, _purchases.GetOrder(orderId)!.Lines[0].Pending);
    }

    [Fact]
    public void Return_takes_stock_back_and_credits_the_supplier()
    {
        var purchase = Buy(4);
        var line = purchase.Lines[0];

        var credit = _purchases.CreateReturn(new PurchaseReturnDraft
        {
            PurchaseId = purchase.Id,
            Date = Today,
            Reason = "Damaged bags",
            FinancialYearLabel = "2026-27",
            Quantities = new Dictionary<long, decimal> { [line.Id] = 1 }
        });

        Assert.Equal("RET/2026-27/0001", credit.Number);
        Assert.Equal(120_000, credit.TotalPaise);
        Assert.Equal(3m, _products.TotalStock(_productId));

        var after = _purchases.Get(purchase.Id)!;
        Assert.Equal(120_000, after.CreditedPaise);
        Assert.Equal(504_000 - 120_000, after.BalancePaise);
    }

    [Fact]
    public void Returning_more_than_was_received_is_refused()
    {
        var purchase = Buy(2);
        var line = purchase.Lines[0];

        var error = Assert.Throws<InvalidOperationException>(() => _purchases.CreateReturn(new PurchaseReturnDraft
        {
            PurchaseId = purchase.Id,
            Date = Today,
            FinancialYearLabel = "2026-27",
            Quantities = new Dictionary<long, decimal> { [line.Id] = 3 }
        }));

        Assert.Contains("can come back", error.Message);
        Assert.Equal(2m, _products.TotalStock(_productId));
    }

    [Fact]
    public void Supplier_statement_runs_purchases_payments_and_credits()
    {
        var purchase = Buy(2, day: 10, paidPaise: 50_000);
        _purchases.Pay(new SupplierPaymentDraft
        {
            SupplierId = _supplierId,
            Date = Today,
            AmountPaise = 40_000,
            FinancialYearLabel = "2026-27"
        });
        _purchases.CreateReturn(new PurchaseReturnDraft
        {
            PurchaseId = purchase.Id,
            Date = Today,
            FinancialYearLabel = "2026-27",
            Quantities = new Dictionary<long, decimal> { [purchase.Lines[0].Id] = 1 }
        });

        var statement = _suppliers.Statement(_supplierId);
        var expectedClosing = _suppliers.TotalOutstanding(_supplierId);

        Assert.Equal(4, statement.Count);
        Assert.Equal(expectedClosing, statement[^1].BalancePaise);
    }

    [Fact]
    public void Purchase_overview_adds_up_for_the_period()
    {
        Buy(2, day: 10, paidPaise: 50_000);

        var overview = _purchases.Overview(new DateOnly(2026, 11, 1), Today);

        Assert.Equal(252_000, overview.PurchasesPaise);
        Assert.Equal(50_000, overview.PaidPaise);
        Assert.Equal(202_000, overview.OutstandingPaise);
    }

    [Fact]
    public void Supplier_list_shows_outstanding_balance()
    {
        Buy(1, paidPaise: 20_000);

        var row = Assert.Single(_suppliers.Overview());

        Assert.Equal(_supplierId, row.SupplierId);
        Assert.Equal(126_000 - 20_000, row.OutstandingPaise);
    }

    [Fact]
    public void Receiving_updates_the_product_cost_price_by_default()
    {
        Buy(2, ratePaise: 125_000);

        Assert.Equal(125_000, _products.Get(_productId)!.PurchasePricePaise);
    }

    [Fact]
    public void Cost_price_update_can_be_switched_off_per_purchase()
    {
        _purchases.Save(new PurchaseDraft
        {
            SupplierId = _supplierId,
            SupplierInvoiceNumber = "KA-30",
            Date = Today,
            FinancialYearLabel = "2026-27",
            UpdateCostPrice = false,
            Lines = new[] { new Core.Purchases.PurchaseDraftLine(_productId, "DAP 50 kg", 1, 1, "DAP-X", null, 130_000, 5m) }
        });

        Assert.Equal(120_000, _products.Get(_productId)!.PurchasePricePaise);
    }

    [Fact]
    public void Cash_refund_on_a_fully_paid_purchase_returns_money_and_leaves_the_credit_note_at_zero()
    {
        var purchase = Buy(1, paidPaise: 126_000);

        var credit = _purchases.CreateReturn(new PurchaseReturnDraft
        {
            PurchaseId = purchase.Id,
            Date = Today,
            Reason = "Returned to supplier",
            CreditNote = false,
            CashRefund = true,
            FinancialYearLabel = "2026-27",
            Quantities = new Dictionary<long, decimal> { [purchase.Lines[0].Id] = 1 }
        });

        Assert.True(credit.RefundPaise > 0);
        Assert.Equal(credit.TotalPaise, credit.RefundPaise);
        Assert.False(credit.CreditNote);

        var after = _purchases.Get(purchase.Id)!;
        Assert.Equal(0, after.CreditedPaise);
        Assert.Equal(0, after.BalancePaise);

        var cash = new CashPositionRepository(_database).Cash(Today, Today);
        Assert.Equal(credit.RefundPaise, cash.SupplierRefundsPaise);
    }

    [Fact]
    public void Cash_refund_on_an_unpaid_purchase_is_refused()
    {
        var purchase = Buy(1);

        var error = Assert.Throws<InvalidOperationException>(() => _purchases.CreateReturn(new PurchaseReturnDraft
        {
            PurchaseId = purchase.Id,
            Date = Today,
            CreditNote = false,
            CashRefund = true,
            FinancialYearLabel = "2026-27",
            Quantities = new Dictionary<long, decimal> { [purchase.Lines[0].Id] = 1 }
        }));

        Assert.Contains("not fully paid", error.Message);
        Assert.Equal(1m, _products.TotalStock(_productId));
    }

    [Fact]
    public void Default_return_still_posts_a_credit_note()
    {
        var purchase = Buy(1);

        var credit = _purchases.CreateReturn(new PurchaseReturnDraft
        {
            PurchaseId = purchase.Id,
            Date = Today,
            CreditNote = true,
            FinancialYearLabel = "2026-27",
            Quantities = new Dictionary<long, decimal> { [purchase.Lines[0].Id] = 1 }
        });

        Assert.True(credit.CreditNote);
        Assert.Equal(0, credit.RefundPaise);
        Assert.Equal(credit.TotalPaise, _purchases.Get(purchase.Id)!.CreditedPaise);
    }
}
