using AgriMunim.Core.Domain;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class CashPositionTests : IDisposable
{
    private readonly TestShop _shop = new();

    public void Dispose() => _shop.Dispose();

    [Fact]
    public void Cash_position_reconciles_every_cash_ledger()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = today.AddDays(-10);

        var supplier = _shop.AddSupplier("Supplier A");
        var product = _shop.AddProduct("Urea 45kg", 20_000, 26_000);
        var customer = _shop.AddCustomer("Ramesh");

        var cashPurchase = _shop.Buy(supplier, product, 10, 20_000, from, paidPaise: 40_000, batchNumber: "C1");
        var creditPurchase = _shop.Buy(supplier, product, 5, 20_000, from.AddDays(1), paidPaise: 0, batchNumber: "C2");

        var cashSale = _shop.Bill(
            customer,
            "Ramesh",
            from.AddDays(2),
            new[] { new BillLineRequest(product, 2, 26_000, 0) },
            paidPaise: 52_000,
            mode: PaymentMode.Cash);

        var creditSale = _shop.Bill(
            customer,
            "Ramesh",
            from.AddDays(3),
            new[] { new BillLineRequest(product, 1, 26_000, 0) },
            paidPaise: 10_000,
            mode: PaymentMode.Cash,
            payments: new[] { new BillPayment(CollectionMode.Cash, 10_000) });

        var cashReceipt = _shop.Repay(customer, "Ramesh", from.AddDays(5), 20_000, CollectionMode.Cash);

        var upiSale = _shop.Bill(
            customer,
            "Ramesh",
            from.AddDays(6),
            new[] { new BillLineRequest(product, 1, 26_000, 0) },
            paidPaise: 26_000,
            mode: PaymentMode.Upi);

        var supplierPayment = _shop.PaySupplier(supplier, "Supplier A", from.AddDays(7), 30_000, CollectionMode.Cash);
        var cashExpense = _shop.AddExpense(_shop.CategoryId("Rent"), from.AddDays(8), 4_000, CollectionMode.Cash);
        var personal = _shop.AddExpense(_shop.CategoryId("Personal Withdrawal"), from.AddDays(9), 15_000, CollectionMode.Cash);

        var position = _shop.Cash.Cash(from, today);

        Assert.Equal(0, position.OpeningCashPaise);
        Assert.Equal(cashSale.PaidPaise + creditSale.PaidPaise, position.CashSalesPaise);
        Assert.Equal(cashReceipt.AmountPaise, position.CashCustomerReceiptsPaise);
        Assert.Equal(cashPurchase.PaidPaise, position.CashPurchasesPaise);
        Assert.Equal(supplierPayment.AmountPaise, position.CashSupplierPaymentsPaise);
        Assert.Equal(cashExpense.AmountPaise, position.CashExpensesPaise);
        Assert.Equal(personal.AmountPaise, position.PersonalWithdrawalsPaise);

        var expectedClosing = 0
                              + cashSale.PaidPaise + creditSale.PaidPaise
                              + cashReceipt.AmountPaise
                              - cashExpense.AmountPaise
                              - personal.AmountPaise
                              - cashPurchase.PaidPaise
                              - supplierPayment.AmountPaise;

        Assert.Equal(expectedClosing, position.ClosingCashPaise);
        Assert.Equal(position.CashInPaise - position.CashOutPaise, position.NetMovementPaise);

        // UPI and credit activity must not leak into the cash figure.
        Assert.Equal(26_000, upiSale.PaidPaise);
        Assert.Equal(0, creditPurchase.PaidPaise);
    }

    [Fact]
    public void Opening_brings_forward_cash_from_before_the_range()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var supplier = _shop.AddSupplier("Opening Supplier");
        var product = _shop.AddProduct("DAP", 30_000, 36_000);
        var customer = _shop.AddCustomer("Suresh");
        _shop.Buy(supplier, product, 10, 30_000, today.AddDays(-5), paidPaise: 0, batchNumber: "O1");

        var dayOneSale = _shop.Bill(
            customer,
            "Suresh",
            today.AddDays(-2),
            new[] { new BillLineRequest(product, 1, 36_000, 0) },
            paidPaise: 36_000,
            mode: PaymentMode.Cash);

        var dayOneExpense = _shop.AddExpense(_shop.CategoryId("Fuel"), today.AddDays(-2), 6_000, CollectionMode.Cash);
        var dayTwoSale = _shop.Bill(
            customer,
            "Suresh",
            today,
            new[] { new BillLineRequest(product, 1, 36_000, 0) },
            paidPaise: 36_000,
            mode: PaymentMode.Cash);

        var position = _shop.Cash.Cash(today, today);

        Assert.Equal(dayOneSale.PaidPaise - dayOneExpense.AmountPaise, position.OpeningCashPaise);
        Assert.Equal(dayTwoSale.PaidPaise, position.CashSalesPaise);
        Assert.Equal(position.OpeningCashPaise + dayTwoSale.PaidPaise, position.ClosingCashPaise);
        Assert.Equal(position.ClosingCashPaise, _shop.Cash.ClosingCashOn(today));
    }

    [Fact]
    public void Today_cash_uses_the_local_calendar_day()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var supplier = _shop.AddSupplier("Today Supplier");
        var product = _shop.AddProduct("Seed", 10_000, 12_000);
        var customer = _shop.AddCustomer("Walk-in");
        _shop.Buy(supplier, product, 10, 10_000, today.AddDays(-1), paidPaise: 0, batchNumber: "T1");
        _shop.Bill(
            customer,
            "Walk-in",
            today,
            new[] { new BillLineRequest(product, 2, 12_000, 0) },
            paidPaise: 24_000,
            mode: PaymentMode.Cash);
        _shop.AddExpense(_shop.CategoryId("Electricity"), today, 3_000, CollectionMode.Cash);

        var todayPosition = _shop.Cash.TodayCash();

        Assert.Equal(24_000, todayPosition.CashSalesPaise);
        Assert.Equal(3_000, todayPosition.CashExpensesPaise);
        Assert.Equal(21_000, todayPosition.ClosingCashPaise);
    }
}
