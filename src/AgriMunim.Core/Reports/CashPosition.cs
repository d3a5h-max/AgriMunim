namespace AgriMunim.Core.Reports;

/// <summary>
/// Cash-on-hand reconciliation for a date range. All movements are cash-method only:
/// customer receipts (counter billing + later repayments) in, expenses and supplier payments out.
/// <para>
/// Closing = Opening
///         + CashSales (billing-time cash receipts)
///         + CashCustomerReceipts (later cash repayments)
///         - CashExpenses (business expenses paid by cash)
///         - PersonalWithdrawals
///         - CashPurchases (cash paid with a purchase)
///         - CashSupplierPayments (later cash payments to suppliers).
/// </para>
/// <para>
/// OpeningCashPaise is the closing position of every cash movement dated before <see cref="From"/>,
/// starting from zero when the shop has no earlier history.
/// </para>
/// </summary>
public sealed record CashPosition(
    DateOnly From,
    DateOnly To,
    long OpeningCashPaise,
    long CashSalesPaise,
    long CashCustomerReceiptsPaise,
    long CashExpensesPaise,
    long PersonalWithdrawalsPaise,
    long CashPurchasesPaise,
    long CashSupplierPaymentsPaise,
    long SalesRefundsPaise,
    long SupplierRefundsPaise,
    long ClosingCashPaise)
{
    public long CashInPaise => CashSalesPaise + CashCustomerReceiptsPaise;

    public long CashOutPaise =>
        CashExpensesPaise + PersonalWithdrawalsPaise + CashPurchasesPaise + CashSupplierPaymentsPaise + SalesRefundsPaise - SupplierRefundsPaise;

    public long NetMovementPaise => CashInPaise - CashOutPaise;
}
