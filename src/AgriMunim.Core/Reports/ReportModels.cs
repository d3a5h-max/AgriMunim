using AgriMunim.Core.Domain;

namespace AgriMunim.Core.Reports;

// ---------------------------------------------------------------------------
// Sales
// ---------------------------------------------------------------------------

public sealed record SalesDayRow(
    DateOnly Date,
    int InvoiceCount,
    long GrossPaise,
    long DiscountPaise,
    long TaxablePaise,
    long GstPaise,
    long NetPaise);

public sealed record SalesMethodRow(
    CollectionMode PaymentMethod,
    long AmountPaise,
    int PaymentCount);

/// <summary>Retail vs wholesale is taken from the customer's category; walk-ins are retail.</summary>
public sealed record SalesChannelRow(
    string Channel,
    int InvoiceCount,
    long NetPaise);

public sealed record SalesInvoiceRow(
    long InvoiceId,
    string Number,
    DateOnly Date,
    string CustomerName,
    bool IsWholesale,
    long GrossPaise,
    long DiscountPaise,
    long TaxablePaise,
    long GstPaise,
    long RoundOffPaise,
    long NetPaise,
    long PaidPaise,
    long BalancePaise);

/// <summary>
/// Gross = pre-discount line value; Taxable = Gross - Discount; Net = Taxable + Gst + RoundOff.
/// Taxable + Gst = GST-reportable turnover; Net is the invoice grand total.
/// </summary>
public sealed record SalesReport(
    DateOnly From,
    DateOnly To,
    int InvoiceCount,
    long GrossPaise,
    long DiscountPaise,
    long TaxablePaise,
    long GstPaise,
    long RoundOffPaise,
    long NetPaise,
    long PaidPaise,
    long OutstandingPaise,
    IReadOnlyList<SalesDayRow> ByDay,
    IReadOnlyList<SalesMethodRow> ByPaymentMethod,
    IReadOnlyList<SalesChannelRow> ByChannel,
    IReadOnlyList<SalesInvoiceRow> Invoices);

// ---------------------------------------------------------------------------
// Products
// ---------------------------------------------------------------------------

public sealed record ProductReportRow(
    long ProductId,
    string Name,
    string Unit,
    decimal Quantity,
    long SalesValuePaise,
    long LatestPurchasePricePaise,
    long CostPaise,
    long ProfitPaise);

/// <summary>Cost and profit use the latest purchase price for every unit sold.</summary>
public sealed record ProductReport(
    DateOnly From,
    DateOnly To,
    long SalesValuePaise,
    long CostPaise,
    long ProfitPaise,
    IReadOnlyList<ProductReportRow> Rows);

// ---------------------------------------------------------------------------
// Customers and Udhaar
// ---------------------------------------------------------------------------

public sealed record CustomerReportRow(
    long CustomerId,
    string Name,
    long SalesPaise,
    long ReceivedPaise,
    long OutstandingPaise,
    long OverduePaise,
    int OverdueDays);

/// <summary>
/// Sales/Receipts are movements inside the range. Outstanding and Overdue are the customer's
/// position as of <paramref name="AsOf"/> across all non-cancelled invoices.
/// </summary>
public sealed record CustomerReport(
    DateOnly From,
    DateOnly To,
    DateOnly AsOf,
    long SalesPaise,
    long ReceivedPaise,
    long OutstandingPaise,
    long OverduePaise,
    IReadOnlyList<CustomerReportRow> Rows);

public sealed record UdhaarBucketRow(
    string Label,
    int MinDays,
    int MaxDays,
    long AmountPaise,
    int InvoiceCount,
    int CustomerCount);

public sealed record UdhaarInvoiceRow(
    long InvoiceId,
    string Number,
    string CustomerName,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    int DaysOverdue,
    long BalancePaise);

/// <summary>
/// Days outstanding = as-of date minus due date (falling back to invoice date), never negative.
/// Buckets are 0-15, 16-30, 31-60 and 60+ days.
/// </summary>
public sealed record UdhaarReport(
    DateOnly AsOf,
    long TotalOutstandingPaise,
    IReadOnlyList<UdhaarBucketRow> Buckets,
    IReadOnlyList<UdhaarInvoiceRow> Invoices);

// ---------------------------------------------------------------------------
// Purchases and suppliers
// ---------------------------------------------------------------------------

public sealed record PurchaseDayRow(
    DateOnly Date,
    int PurchaseCount,
    long NetPaise,
    long InputGstPaise);

public sealed record PurchaseSupplierRow(
    long SupplierId,
    string Name,
    int PurchaseCount,
    long NetPaise,
    long PaidPaise,
    long OutstandingPaise);

public sealed record PurchaseInvoiceRow(
    long PurchaseId,
    string Number,
    string SupplierInvoiceNumber,
    DateOnly Date,
    string SupplierName,
    long GrossPaise,
    long DiscountPaise,
    long TaxablePaise,
    long InputGstPaise,
    long NetPaise,
    long PaidPaise,
    long BalancePaise);

public sealed record PurchaseReport(
    DateOnly From,
    DateOnly To,
    int PurchaseCount,
    long GrossPaise,
    long DiscountPaise,
    long TaxablePaise,
    long InputGstPaise,
    long NetPaise,
    long PaidPaise,
    long OutstandingPaise,
    IReadOnlyList<PurchaseDayRow> ByDay,
    IReadOnlyList<PurchaseSupplierRow> BySupplier,
    IReadOnlyList<PurchaseInvoiceRow> Purchases);

public sealed record SupplierReportRow(
    long SupplierId,
    string Name,
    int PurchaseCount,
    long PurchasesPaise,
    long PaidPaise,
    long OutstandingPaise);

/// <summary>Purchases and payments are in-range movements; Outstanding is the all-time payable at To.</summary>
public sealed record SupplierReport(
    DateOnly From,
    DateOnly To,
    long PurchasesPaise,
    long PaidPaise,
    long OutstandingPaise,
    IReadOnlyList<SupplierReportRow> Rows);

// ---------------------------------------------------------------------------
// Expenses
// ---------------------------------------------------------------------------

public sealed record ExpenseDayRow(DateOnly Date, long BusinessPaise, long PersonalPaise);

/// <summary>BusinessTotal excludes personal withdrawals; PersonalWithdrawal is reported beside it.</summary>
public sealed record ExpenseReport(
    DateOnly From,
    DateOnly To,
    long BusinessTotalPaise,
    long PersonalWithdrawalPaise,
    long TotalOutflowPaise,
    IReadOnlyList<ExpenseCategoryTotal> ByCategory,
    IReadOnlyList<ExpenseDayRow> ByDay,
    IReadOnlyList<ExpenseMethodTotal> ByPaymentMethod,
    IReadOnlyList<Expense> Expenses);

// ---------------------------------------------------------------------------
// Stock and profit
// ---------------------------------------------------------------------------

public sealed record StockRow(
    long ProductId,
    string Name,
    string Unit,
    decimal Quantity,
    long LatestPurchasePricePaise,
    long ValuationPaise,
    decimal MinimumStock,
    bool IsLowStock,
    decimal NearExpiryQuantity,
    decimal ExpiredQuantity);

/// <summary>
/// Quantities are saleable-batch quantities as of the report date. Valuation uses the latest purchase price.
/// Near expiry means expiring within the next 30 days; expired means the expiry date is before the as-of date.
/// </summary>
public sealed record StockReport(
    DateOnly AsOf,
    int ProductCount,
    long TotalValuationPaise,
    IReadOnlyList<StockRow> Rows,
    IReadOnlyList<StockRow> LowStock,
    IReadOnlyList<StockRow> NearExpiry,
    IReadOnlyList<StockRow> Expired);

/// <summary>
/// Revenue excludes GST. COGS values every sold unit at the product's latest purchase price.
/// NetProfit = Revenue - Cogs - BusinessExpense (personal withdrawals are not a business cost).
/// </summary>
public sealed record ProfitReport(
    DateOnly From,
    DateOnly To,
    long RevenuePaise,
    long CogsPaise,
    long GrossProfitPaise,
    long BusinessExpensePaise,
    long NetProfitPaise,
    string CostingMethod);


// ---------------------------------------------------------------------------
// Sales returns
// ---------------------------------------------------------------------------

public sealed record SalesReturnReportRow(
    string Number,
    DateOnly Date,
    string InvoiceNumber,
    string CustomerName,
    string ProductName,
    string BatchNumber,
    decimal Quantity,
    int Condition,
    int Settlement,
    string Reason,
    long CreditPaise,
    long RefundPaise);

public sealed record SalesReturnReport(
    DateOnly From,
    DateOnly To,
    int ReturnCount,
    long TotalCreditPaise,
    long CashRefundPaise,
    long UdhaarAdjustedPaise,
    IReadOnlyList<SalesReturnReportRow> Rows);
