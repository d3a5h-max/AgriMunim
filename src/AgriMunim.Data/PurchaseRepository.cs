using System.Globalization;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Core.Purchases;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

public sealed record PurchaseDraft
{
    public long SupplierId { get; init; }
    public string SupplierInvoiceNumber { get; init; } = string.Empty;
    public DateOnly Date { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public DateOnly? DueDate { get; init; }
    public string Notes { get; init; } = string.Empty;
    public string FinancialYearLabel { get; init; } = string.Empty;
    public bool InterState { get; init; }
    public bool TaxApplicable { get; init; } = true;
    public long PaidPaise { get; init; }
    public long? PurchaseOrderId { get; init; }
    public bool AllowNegativeStock { get; init; }

    /// <summary>When set, receiving a line moves the product's cost price to this purchase's rate.</summary>
    public bool UpdateCostPrice { get; init; } = true;
    public IReadOnlyList<PurchaseDraftLine> Lines { get; init; } = Array.Empty<PurchaseDraftLine>();
}

public sealed record PurchaseOrderDraft
{
    public long SupplierId { get; init; }
    public DateOnly OrderDate { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public DateOnly? ExpectedDate { get; init; }
    public string Notes { get; init; } = string.Empty;
    public string FinancialYearLabel { get; init; } = string.Empty;
    public IReadOnlyList<PurchaseOrderLineDraft> Lines { get; init; } = Array.Empty<PurchaseOrderLineDraft>();
}

public readonly record struct PurchaseOrderLineDraft(
    long ProductId,
    string ProductName,
    decimal QuantityOrdered,
    long RatePaise,
    decimal GstRatePercent);

public sealed record SupplierPaymentDraft
{
    public long SupplierId { get; init; }
    public string SupplierName { get; init; } = string.Empty;
    public DateOnly Date { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public long AmountPaise { get; init; }
    public CollectionMode Mode { get; init; } = CollectionMode.Cash;
    public string Reference { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public string FinancialYearLabel { get; init; } = string.Empty;
    public Guid ClientToken { get; init; } = Guid.NewGuid();
    public IReadOnlyList<SupplierAllocationRow>? Allocations { get; init; }
}

public sealed record PurchaseReturnDraft
{
    /// <summary>Supplier pays the value back in cash instead of issuing a credit note.</summary>
    public bool CashRefund { get; init; }

    public long PurchaseId { get; init; }
    public DateOnly Date { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public string Reason { get; init; } = string.Empty;
    public bool CreditNote { get; init; } = true;
    public bool AllowNegativeStock { get; init; }
    public string FinancialYearLabel { get; init; } = string.Empty;

    /// <summary>Quantity to send back per purchase line; lines left out or at zero are ignored.</summary>
    public IReadOnlyDictionary<long, decimal> Quantities { get; init; } = new Dictionary<long, decimal>();
}

public sealed record PriceHistoryRow(DateOnly Date, string SupplierName, string PurchaseNumber, long RatePaise);

public sealed record PurchaseOverview(long PurchasesPaise, long PaidPaise, long OutstandingPaise, int OpenOrders);

/// <summary>
/// Purchase entry, receiving into batches, payments to suppliers and returns. Receiving is one
/// transaction: purchase, batches, stock movements and the order's received quantities move together.
/// </summary>
public sealed class PurchaseRepository
{
    private readonly AppDatabase _database;

    public PurchaseRepository(AppDatabase database) => _database = database;

    public Purchase Save(PurchaseDraft draft)
    {
        if (draft.SupplierId <= 0)
            throw new InvalidOperationException("Choose the supplier.");
        if (draft.Lines.Count == 0)
            throw new InvalidOperationException("A purchase needs at least one line.");
        if (draft.PaidPaise < 0)
            throw new InvalidOperationException("The amount paid cannot be negative.");

        var received = draft.Lines.Where(line => line.QuantityReceived > 0).ToList();
        if (received.Count == 0)
            throw new InvalidOperationException("Enter the quantity received for at least one line.");

        var lineTotals = received
            .Select(line => PurchaseCalculator.Line(line, draft.InterState, draft.TaxApplicable))
            .ToList();
        var totals = PurchaseCalculator.Total(lineTotals);

        if (draft.PaidPaise > totals.GrandTotalPaise)
            throw new InvalidOperationException(
                $"The amount paid cannot be more than the purchase total of ₹{Amount.Format(totals.GrandTotalPaise)}.");

        var financialYear = Label(draft.FinancialYearLabel, draft.Date);

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        var supplier = SupplierName(connection, transaction, draft.SupplierId);
        var number = PurchaseNumbering.Purchase(financialYear, NextSerial(connection, transaction, "purchase_sequence", financialYear));

        var purchaseId = InsertPurchase(connection, transaction, draft, supplier, number, totals);

        for (var index = 0; index < received.Count; index++)
        {
            var line = received[index];
            var lineTotal = lineTotals[index];
            ReceiveLine(connection, transaction, purchaseId, draft, number, line, lineTotal);
        }

        if (draft.PaidPaise > 0)
        {
            var paymentId = InsertSupplierPayment(
                connection, transaction, draft.SupplierId, supplier, draft.Date, draft.PaidPaise,
                CollectionMode.Cash, string.Empty, $"Paid with purchase {number}", financialYear, null, true);

            using var allocate = connection.CreateCommand();
            allocate.Transaction = transaction;
            allocate.CommandText = """
                INSERT INTO supplier_payment_allocation (payment_id, purchase_id, amount_paise)
                VALUES ($payment, $purchase, $amount);
                """;
            allocate.Parameters.AddWithValue("$payment", paymentId);
            allocate.Parameters.AddWithValue("$purchase", purchaseId);
            allocate.Parameters.AddWithValue("$amount", draft.PaidPaise);
            allocate.ExecuteNonQuery();
        }

        if (draft.PurchaseOrderId is > 0)
            UpdateOrderAfterReceipt(connection, transaction, draft.PurchaseOrderId.Value, received);

        transaction.Commit();
        return Get(purchaseId)!;
    }

    public Purchase? Get(long purchaseId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, number, purchase_order_id, supplier_id, supplier_name, supplier_invoice_number, invoice_date,
                   due_date, sub_total_paise, tax_paise, round_off_paise, grand_total_paise, paid_paise,
                   credited_paise, status, notes
            FROM purchase WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", purchaseId);

        Purchase? purchase = null;
        using (var rows = command.ExecuteReader())
        {
            if (!rows.Read()) return null;
            purchase = new Purchase
            {
                Id = rows.GetInt64(0),
                Number = rows.GetString(1),
                PurchaseOrderId = rows.IsDBNull(2) ? null : rows.GetInt64(2),
                SupplierId = rows.GetInt64(3),
                SupplierName = rows.GetString(4),
                SupplierInvoiceNumber = rows.GetString(5),
                Date = DateOnly.ParseExact(rows.GetString(6), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                DueDate = rows.IsDBNull(7) ? null : DateOnly.ParseExact(rows.GetString(7), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                SubTotalPaise = rows.GetInt64(8),
                TaxPaise = rows.GetInt64(9),
                RoundOffPaise = rows.GetInt64(10),
                GrandTotalPaise = rows.GetInt64(11),
                PaidPaise = rows.GetInt64(12),
                CreditedPaise = rows.GetInt64(13),
                Status = (PurchaseStatus)rows.GetInt32(14),
                Notes = rows.GetString(15)
            };
        }

        using (var lines = connection.CreateCommand())
        {
            lines.CommandText = """
                SELECT l.id, l.product_id, l.product_name, l.batch_id, l.batch_number, l.expiry_date,
                       l.quantity_ordered, l.quantity_received, l.rate_paise, l.gst_rate, l.taxable_paise, l.tax_paise,
                       COALESCE((SELECT SUM(CAST(rl.quantity AS REAL)) FROM purchase_return_line rl
                                 WHERE rl.purchase_line_id = l.id), 0)
                FROM purchase_line l
                WHERE l.purchase_id = $id
                ORDER BY l.id;
                """;
            lines.Parameters.AddWithValue("$id", purchaseId);

            using var rows = lines.ExecuteReader();
            while (rows.Read())
            {
                purchase.Lines.Add(new PurchaseLine
                {
                    Id = rows.GetInt64(0),
                    PurchaseId = purchaseId,
                    ProductId = rows.GetInt64(1),
                    ProductName = rows.GetString(2),
                    BatchId = rows.IsDBNull(3) ? null : rows.GetInt64(3),
                    BatchNumber = rows.GetString(4),
                    ExpiryDate = rows.IsDBNull(5) ? null : DateOnly.ParseExact(rows.GetString(5), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    QuantityOrdered = decimal.Parse(rows.GetString(6), CultureInfo.InvariantCulture),
                    QuantityReceived = decimal.Parse(rows.GetString(7), CultureInfo.InvariantCulture),
                    RatePaise = rows.GetInt64(8),
                    GstRatePercent = decimal.Parse(rows.GetString(9), CultureInfo.InvariantCulture),
                    TaxablePaise = rows.GetInt64(10),
                    TaxPaise = rows.GetInt64(11),
                    QuantityReturned = Convert.ToDecimal(rows.GetDouble(12))
                });
            }
        }

        return purchase;
    }

    public IReadOnlyList<Purchase> Recent(int limit = 50)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id FROM purchase ORDER BY invoice_date DESC, id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var ids = new List<long>();
        using (var rows = command.ExecuteReader())
            while (rows.Read()) ids.Add(rows.GetInt64(0));

        return ids.Select(id => Get(id)!).ToList();
    }

    public PurchaseOverview Overview(DateOnly from, DateOnly to)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(SUM(grand_total_paise), 0),
                   COALESCE(SUM(paid_paise + credited_paise), 0),
                   COALESCE(SUM(grand_total_paise - paid_paise - credited_paise), 0)
            FROM purchase
            WHERE status = 0 AND invoice_date >= $from AND invoice_date <= $to;
            """;
        command.Parameters.AddWithValue("$from", Text(from));
        command.Parameters.AddWithValue("$to", Text(to));

        long purchases = 0, paid = 0, outstanding = 0;
        using (var rows = command.ExecuteReader())
        {
            if (rows.Read())
            {
                purchases = rows.GetInt64(0);
                paid = rows.GetInt64(1);
                outstanding = rows.GetInt64(2);
            }
        }

        using var orders = connection.CreateCommand();
        orders.CommandText = "SELECT COUNT(*) FROM purchase_order WHERE status = 0;";
        var openOrders = Convert.ToInt32(orders.ExecuteScalar());

        return new PurchaseOverview(purchases, paid, outstanding, openOrders);
    }

    public IReadOnlyList<PriceHistoryRow> PriceHistory(long productId, int limit = 20)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.invoice_date, p.supplier_name, p.number, l.rate_paise
            FROM purchase_line l
            JOIN purchase p ON p.id = l.purchase_id
            WHERE l.product_id = $product AND p.status = 0
            ORDER BY p.invoice_date DESC, p.id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$product", productId);
        command.Parameters.AddWithValue("$limit", limit);

        var history = new List<PriceHistoryRow>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            history.Add(new PriceHistoryRow(
                DateOnly.ParseExact(rows.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                rows.GetString(1),
                rows.GetString(2),
                rows.GetInt64(3)));
        }

        return history;
    }

    public IReadOnlyList<OutstandingPurchase> Outstanding(long supplierId)
    {
        using var connection = _database.Open();
        return Outstanding(connection, null, supplierId);
    }

    /// <summary>Money paid to a supplier, settled oldest purchase first unless the owner allocates it.</summary>
    public SupplierPayment Pay(SupplierPaymentDraft draft)
    {
        if (draft.AmountPaise <= 0)
            throw new ArgumentOutOfRangeException(nameof(draft), "A payment must be more than zero.");
        if (draft.SupplierId <= 0)
            throw new InvalidOperationException("Choose the supplier.");

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        if (TokenExists(connection, transaction, draft.ClientToken))
            throw new InvalidOperationException("This payment has already been recorded.");

        var outstanding = Outstanding(connection, transaction, draft.SupplierId);
        var allocations = draft.Allocations is null
            ? AllocateOldestFirst(draft.AmountPaise, outstanding)
            : Checked(draft, outstanding);

        var financialYear = Label(draft.FinancialYearLabel, draft.Date);
        var number = PurchaseNumbering.SupplierReceipt(
            financialYear,
            NextSerial(connection, transaction, "supplier_payment_sequence", financialYear));

        var payment = new SupplierPayment
        {
            ReceiptNumber = number,
            SupplierId = draft.SupplierId,
            SupplierName = draft.SupplierName,
            Date = draft.Date,
            AmountPaise = draft.AmountPaise,
            Mode = draft.Mode,
            Reference = draft.Reference.Trim(),
            Note = draft.Note.Trim()
        };
        payment.Allocations.AddRange(allocations);

        payment.Id = InsertSupplierPayment(
            connection, transaction, draft.SupplierId, draft.SupplierName, draft.Date, draft.AmountPaise,
            draft.Mode, payment.Reference, payment.Note, financialYear, draft.ClientToken);

        foreach (var allocation in allocations)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO supplier_payment_allocation (payment_id, purchase_id, amount_paise)
                VALUES ($payment, $purchase, $amount);
                """;
            insert.Parameters.AddWithValue("$payment", payment.Id);
            insert.Parameters.AddWithValue("$purchase", allocation.PurchaseId);
            insert.Parameters.AddWithValue("$amount", allocation.AmountPaise);
            insert.ExecuteNonQuery();

            using var settle = connection.CreateCommand();
            settle.Transaction = transaction;
            settle.CommandText = "UPDATE purchase SET paid_paise = paid_paise + $amount WHERE id = $purchase;";
            settle.Parameters.AddWithValue("$amount", allocation.AmountPaise);
            settle.Parameters.AddWithValue("$purchase", allocation.PurchaseId);
            settle.ExecuteNonQuery();
        }

        transaction.Commit();
        return payment;
    }

    public IReadOnlyList<SupplierPayment> PaymentHistory(long supplierId, int limit = 50)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, receipt_number, payment_date, amount_paise, mode, reference, note
            FROM supplier_payment
            WHERE supplier_id = $supplier
            ORDER BY payment_date DESC, id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$supplier", supplierId);
        command.Parameters.AddWithValue("$limit", limit);

        var payments = new List<SupplierPayment>();
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                payments.Add(new SupplierPayment
                {
                    Id = rows.GetInt64(0),
                    ReceiptNumber = rows.GetString(1),
                    SupplierId = supplierId,
                    Date = DateOnly.ParseExact(rows.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    AmountPaise = rows.GetInt64(3),
                    Mode = (CollectionMode)rows.GetInt32(4),
                    Reference = rows.GetString(5),
                    Note = rows.GetString(6)
                });
            }
        }

        return payments;
    }

    public long CreateOrder(PurchaseOrderDraft draft)
    {
        if (draft.SupplierId <= 0) throw new InvalidOperationException("Choose the supplier.");
        if (draft.Lines.Count == 0) throw new InvalidOperationException("A purchase order needs at least one line.");
        if (draft.Lines.Any(line => line.QuantityOrdered <= 0))
            throw new InvalidOperationException("Every ordered quantity must be more than zero.");

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        var financialYear = Label(draft.FinancialYearLabel, draft.OrderDate);
        var supplier = SupplierName(connection, transaction, draft.SupplierId);
        var number = PurchaseNumbering.Order(
            financialYear,
            NextSerial(connection, transaction, "purchase_order_sequence", financialYear));

        long orderId;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO purchase_order (number, supplier_id, supplier_name, order_date, expected_date, status, notes, created_at)
                VALUES ($number, $supplier, $name, $date, $expected, 0, $notes, $now);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$number", number);
            command.Parameters.AddWithValue("$supplier", draft.SupplierId);
            command.Parameters.AddWithValue("$name", supplier);
            command.Parameters.AddWithValue("$date", Text(draft.OrderDate));
            command.Parameters.AddWithValue("$expected", draft.ExpectedDate.HasValue ? Text(draft.ExpectedDate.Value) : (object)DBNull.Value);
            command.Parameters.AddWithValue("$notes", draft.Notes.Trim());
            command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            orderId = Convert.ToInt64(command.ExecuteScalar());
        }

        foreach (var line in draft.Lines)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO purchase_order_line (order_id, product_id, product_name, quantity_ordered, quantity_received, rate_paise, gst_rate)
                VALUES ($order, $product, $name, $quantity, '0', $rate, $gst);
                """;
            command.Parameters.AddWithValue("$order", orderId);
            command.Parameters.AddWithValue("$product", line.ProductId);
            command.Parameters.AddWithValue("$name", line.ProductName);
            command.Parameters.AddWithValue("$quantity", line.QuantityOrdered.ToString(CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$rate", line.RatePaise);
            command.Parameters.AddWithValue("$gst", line.GstRatePercent.ToString(CultureInfo.InvariantCulture));
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        return orderId;
    }

    public PurchaseOrder? GetOrder(long orderId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, number, supplier_id, supplier_name, order_date, expected_date, status, notes
            FROM purchase_order WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", orderId);

        PurchaseOrder? order = null;
        using (var rows = command.ExecuteReader())
        {
            if (!rows.Read()) return null;
            order = new PurchaseOrder
            {
                Id = rows.GetInt64(0),
                Number = rows.GetString(1),
                SupplierId = rows.GetInt64(2),
                SupplierName = rows.GetString(3),
                OrderDate = DateOnly.ParseExact(rows.GetString(4), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                ExpectedDate = rows.IsDBNull(5) ? null : DateOnly.ParseExact(rows.GetString(5), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Status = (PurchaseOrderStatus)rows.GetInt32(6),
                Notes = rows.GetString(7)
            };
        }

        using (var lines = connection.CreateCommand())
        {
            lines.CommandText = """
                SELECT id, product_id, product_name, quantity_ordered, quantity_received, rate_paise, gst_rate
                FROM purchase_order_line WHERE order_id = $id ORDER BY id;
                """;
            lines.Parameters.AddWithValue("$id", orderId);

            using var rows = lines.ExecuteReader();
            while (rows.Read())
            {
                order.Lines.Add(new PurchaseOrderLine
                {
                    Id = rows.GetInt64(0),
                    OrderId = orderId,
                    ProductId = rows.GetInt64(1),
                    ProductName = rows.GetString(2),
                    QuantityOrdered = decimal.Parse(rows.GetString(3), CultureInfo.InvariantCulture),
                    QuantityReceived = decimal.Parse(rows.GetString(4), CultureInfo.InvariantCulture),
                    RatePaise = rows.GetInt64(5),
                    GstRatePercent = decimal.Parse(rows.GetString(6), CultureInfo.InvariantCulture)
                });
            }
        }

        return order;
    }

    public IReadOnlyList<PurchaseOrder> Orders(bool openOnly = false)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id FROM purchase_order
            WHERE ($open = 0 OR status = 0)
            ORDER BY order_date DESC, id DESC;
            """;
        command.Parameters.AddWithValue("$open", openOnly ? 1 : 0);

        var ids = new List<long>();
        using (var rows = command.ExecuteReader())
            while (rows.Read()) ids.Add(rows.GetInt64(0));

        return ids.Select(id => GetOrder(id)!).ToList();
    }

    public void CloseOrder(long orderId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE purchase_order SET status = 2 WHERE id = $id AND status = 0;";
        command.Parameters.AddWithValue("$id", orderId);
        command.ExecuteNonQuery();
    }

    /// <summary>Sends goods back: stock leaves the batch, and a credit note reduces the supplier balance.</summary>
    public PurchaseReturn CreateReturn(PurchaseReturnDraft draft)
    {
        var purchase = Get(draft.PurchaseId)
            ?? throw new InvalidOperationException("The purchase does not exist.");
        if (purchase.Status != PurchaseStatus.Active)
            throw new InvalidOperationException("A cancelled purchase cannot be returned against.");

        var returns = draft.Quantities.Where(pair => pair.Value > 0).ToList();
        if (returns.Count == 0)
            throw new InvalidOperationException("Enter the quantity being returned.");

        if (draft.CashRefund && purchase.BalancePaise > 0)
            throw new InvalidOperationException(
                "This purchase is not fully paid to the supplier, so a cash refund is not possible. Use a credit note.");

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        var financialYear = Label(draft.FinancialYearLabel, draft.Date);
        var number = PurchaseNumbering.Return(
            financialYear,
            NextSerial(connection, transaction, "purchase_return_sequence", financialYear));

        long returnId;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO purchase_return (number, purchase_id, supplier_id, return_date, reason, credit_note, total_paise, created_at)
                VALUES ($number, $purchase, $supplier, $date, $reason, $credit, 0, $now);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$number", number);
            command.Parameters.AddWithValue("$purchase", purchase.Id);
            command.Parameters.AddWithValue("$supplier", purchase.SupplierId);
            command.Parameters.AddWithValue("$date", Text(draft.Date));
            command.Parameters.AddWithValue("$reason", draft.Reason.Trim());
            command.Parameters.AddWithValue("$credit", draft.CreditNote && !draft.CashRefund ? 1 : 0);
            command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            returnId = Convert.ToInt64(command.ExecuteScalar());
        }

        long total = 0;
        foreach (var (lineId, quantity) in returns)
        {
            var line = purchase.Lines.FirstOrDefault(candidate => candidate.Id == lineId)
                ?? throw new InvalidOperationException("A line on this return is not part of the purchase.");

            var alreadyReturned = ReturnedQuantity(connection, transaction, lineId);
            if (quantity > line.QuantityReceived - alreadyReturned)
                throw new InvalidOperationException(
                    $"{line.ProductName}: only {UnitsLabel(line.QuantityReceived - alreadyReturned)} can come back.");

            var amount = (long)Math.Round(line.RatePaise * quantity, MidpointRounding.AwayFromZero);
            total += amount;

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO purchase_return_line (return_id, purchase_line_id, product_id, product_name, batch_id,
                                                      quantity, rate_paise, amount_paise)
                    VALUES ($return, $line, $product, $name, $batch, $quantity, $rate, $amount);
                    """;
                command.Parameters.AddWithValue("$return", returnId);
                command.Parameters.AddWithValue("$line", lineId);
                command.Parameters.AddWithValue("$product", line.ProductId);
                command.Parameters.AddWithValue("$name", line.ProductName);
                command.Parameters.AddWithValue("$batch", (object?)line.BatchId ?? DBNull.Value);
                command.Parameters.AddWithValue("$quantity", quantity.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("$rate", line.RatePaise);
                command.Parameters.AddWithValue("$amount", amount);
                command.ExecuteNonQuery();
            }

            if (line.BatchId is > 0)
                MoveBatch(connection, transaction, line.BatchId.Value, -quantity, draft.AllowNegativeStock);

            RecordMovement(connection, transaction, line.ProductId, line.BatchId, StockMovementType.PurchaseReturn, -quantity,
                $"Return {number} to {purchase.SupplierName}");
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "UPDATE purchase_return SET total_paise = $total, refund_paise = $refund WHERE id = $id;";
            command.Parameters.AddWithValue("$total", total);
            command.Parameters.AddWithValue("$refund", draft.CashRefund ? total : 0);
            command.Parameters.AddWithValue("$id", returnId);
            command.ExecuteNonQuery();
        }

        if (draft.CreditNote && !draft.CashRefund)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE purchase SET credited_paise = credited_paise + $total WHERE id = $purchase;";
            command.Parameters.AddWithValue("$total", total);
            command.Parameters.AddWithValue("$purchase", purchase.Id);
            command.ExecuteNonQuery();
        }

        transaction.Commit();

        return new PurchaseReturn
        {
            Id = returnId,
            Number = number,
            PurchaseId = purchase.Id,
            SupplierId = purchase.SupplierId,
            Date = draft.Date,
            Reason = draft.Reason,
            CreditNote = draft.CreditNote && !draft.CashRefund,
            TotalPaise = total,
            RefundPaise = draft.CashRefund ? total : 0
        };
    }

    public IReadOnlyList<PurchaseReturn> Returns(long purchaseId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, number, supplier_id, return_date, reason, credit_note, total_paise, refund_paise
            FROM purchase_return WHERE purchase_id = $purchase ORDER BY return_date DESC, id DESC;
            """;
        command.Parameters.AddWithValue("$purchase", purchaseId);

        var returns = new List<PurchaseReturn>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            returns.Add(new PurchaseReturn
            {
                Id = rows.GetInt64(0),
                Number = rows.GetString(1),
                PurchaseId = purchaseId,
                SupplierId = rows.GetInt64(2),
                Date = DateOnly.ParseExact(rows.GetString(3), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Reason = rows.GetString(4),
                CreditNote = rows.GetInt32(5) == 1,
                TotalPaise = rows.GetInt64(6),
                RefundPaise = rows.GetInt64(7)
            });
        }

        return returns;
    }

    private static List<SupplierAllocationRow> AllocateOldestFirst(long amountPaise, IReadOnlyList<OutstandingPurchase> outstanding)
    {
        var open = outstanding.Where(row => row.BalancePaise > 0).OrderBy(row => row.Date).ThenBy(row => row.PurchaseId).ToList();
        if (open.Count == 0)
            throw new InvalidOperationException("This supplier has nothing outstanding.");
        if (amountPaise > open.Sum(row => row.BalancePaise))
            throw new InvalidOperationException(
                $"A payment cannot be more than the outstanding ₹{Amount.Format(open.Sum(row => row.BalancePaise))}.");

        var allocations = new List<SupplierAllocationRow>();
        var left = amountPaise;
        foreach (var row in open)
        {
            if (left == 0) break;
            var take = Math.Min(left, row.BalancePaise);
            allocations.Add(new SupplierAllocationRow(row.PurchaseId, row.Number, take));
            left -= take;
        }

        return allocations;
    }

    private static List<SupplierAllocationRow> Checked(SupplierPaymentDraft draft, IReadOnlyList<OutstandingPurchase> outstanding)
    {
        var open = outstanding.ToDictionary(row => row.PurchaseId);
        var rows = draft.Allocations!.Where(row => row.AmountPaise != 0).ToList();
        if (rows.Count == 0) throw new InvalidOperationException("Choose at least one purchase for this payment.");

        foreach (var row in rows)
        {
            if (row.AmountPaise < 0) throw new InvalidOperationException("An allocated amount cannot be negative.");
            if (!open.TryGetValue(row.PurchaseId, out var purchase))
                throw new InvalidOperationException("That purchase is not outstanding.");
            if (row.AmountPaise > purchase.BalancePaise)
                throw new InvalidOperationException($"Purchase {purchase.Number} has only ₹{Amount.Format(purchase.BalancePaise)} left.");
        }

        var sum = rows.Sum(row => row.AmountPaise);
        if (sum != draft.AmountPaise)
            throw new InvalidOperationException(
                $"The allocated amounts add up to ₹{Amount.Format(sum)} but the payment is ₹{Amount.Format(draft.AmountPaise)}.");

        return rows
            .Select(row => new SupplierAllocationRow(row.PurchaseId, open[row.PurchaseId].Number, row.AmountPaise))
            .ToList();
    }

    private static List<OutstandingPurchase> Outstanding(SqliteConnection connection, SqliteTransaction? transaction, long supplierId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, number, invoice_date, due_date, grand_total_paise, paid_paise, credited_paise
            FROM purchase
            WHERE supplier_id = $supplier AND status = 0
              AND grand_total_paise > paid_paise + credited_paise
            ORDER BY invoice_date, id;
            """;
        command.Parameters.AddWithValue("$supplier", supplierId);

        var rows = new List<OutstandingPurchase>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new OutstandingPurchase(
                reader.GetInt64(0),
                reader.GetString(1),
                DateOnly.ParseExact(reader.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                reader.IsDBNull(3) ? null : DateOnly.ParseExact(reader.GetString(3), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                reader.GetInt64(4),
                reader.GetInt64(5),
                reader.GetInt64(6)));
        }

        return rows;
    }

    private static long InsertPurchase(
        SqliteConnection connection,
        SqliteTransaction transaction,
        PurchaseDraft draft,
        string supplierName,
        string number,
        PurchaseTotals totals)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO purchase (number, purchase_order_id, supplier_id, supplier_name, supplier_invoice_number,
                                  invoice_date, due_date, sub_total_paise, taxable_paise, cgst_paise, sgst_paise,
                                  igst_paise, tax_paise, round_off_paise, grand_total_paise, paid_paise, credited_paise,
                                  status, notes, created_at)
            VALUES ($number, $order, $supplier, $name, $invoice, $date, $due, $sub, $taxable, $cgst, $sgst,
                    $igst, $tax, $round, $grand, $paid, 0, 0, $notes, $now);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$number", number);
        command.Parameters.AddWithValue("$order", (object?)draft.PurchaseOrderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$supplier", draft.SupplierId);
        command.Parameters.AddWithValue("$name", supplierName);
        command.Parameters.AddWithValue("$invoice", draft.SupplierInvoiceNumber.Trim());
        command.Parameters.AddWithValue("$date", Text(draft.Date));
        command.Parameters.AddWithValue("$due", draft.DueDate.HasValue ? Text(draft.DueDate.Value) : (object)DBNull.Value);
        command.Parameters.AddWithValue("$sub", totals.SubTotalPaise);
        command.Parameters.AddWithValue("$taxable", totals.TaxablePaise);
        command.Parameters.AddWithValue("$cgst", totals.CgstPaise);
        command.Parameters.AddWithValue("$sgst", totals.SgstPaise);
        command.Parameters.AddWithValue("$igst", totals.IgstPaise);
        command.Parameters.AddWithValue("$tax", totals.TaxPaise);
        command.Parameters.AddWithValue("$round", totals.RoundOffPaise);
        command.Parameters.AddWithValue("$grand", totals.GrandTotalPaise);
        command.Parameters.AddWithValue("$paid", draft.PaidPaise);
        command.Parameters.AddWithValue("$notes", draft.Notes.Trim());
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static void ReceiveLine(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long purchaseId,
        PurchaseDraft draft,
        string number,
        PurchaseDraftLine line,
        PurchaseLineTotals totals)
    {
        var batchId = InsertBatch(connection, transaction, line, draft.Date);
        RecordMovement(connection, transaction, line.ProductId, batchId, StockMovementType.Purchase, line.QuantityReceived,
            $"Purchase {number}");
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO purchase_line (purchase_id, product_id, product_name, batch_id, batch_number, expiry_date,
                                       quantity_ordered, quantity_received, rate_paise, gst_rate, taxable_paise, tax_paise)
            VALUES ($purchase, $product, $name, $batch, $batchNumber, $expiry,
                    $ordered, $received, $rate, $gst, $taxable, $tax);
            """;
        command.Parameters.AddWithValue("$purchase", purchaseId);
        command.Parameters.AddWithValue("$product", line.ProductId);
        command.Parameters.AddWithValue("$name", line.ProductName);
        command.Parameters.AddWithValue("$batch", batchId);
        command.Parameters.AddWithValue("$batchNumber", line.BatchNumber.Trim());
        command.Parameters.AddWithValue("$expiry", line.ExpiryDate.HasValue ? Text(line.ExpiryDate.Value) : (object)DBNull.Value);
        command.Parameters.AddWithValue("$ordered", line.QuantityOrdered.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$received", line.QuantityReceived.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$rate", line.RatePaise);
        command.Parameters.AddWithValue("$gst", line.GstRatePercent.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$taxable", totals.TaxablePaise);
        command.Parameters.AddWithValue("$tax", totals.TaxPaise);
        command.ExecuteNonQuery();

        if (draft.UpdateCostPrice && line.QuantityReceived > 0)
        {
            using var price = connection.CreateCommand();
            price.Transaction = transaction;
            price.CommandText = "UPDATE product SET purchase_price_paise = $rate WHERE id = $product;";
            price.Parameters.AddWithValue("$rate", line.RatePaise);
            price.Parameters.AddWithValue("$product", line.ProductId);
            price.ExecuteNonQuery();
        }
    }

    private static long InsertBatch(SqliteConnection connection, SqliteTransaction transaction, PurchaseDraftLine line, DateOnly date)
    {
        if (line.QuantityReceived <= 0) throw new InvalidOperationException("A received quantity must be more than zero.");

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO product_batch (product_id, batch_number, expiry_date, quantity, cost_paise, state, received_at)
            VALUES ($product, $batch, $expiry, $quantity, $cost, 0, $received);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$product", line.ProductId);
        command.Parameters.AddWithValue("$batch", line.BatchNumber.Trim().Length == 0 ? "NO-BATCH" : line.BatchNumber.Trim());
        command.Parameters.AddWithValue("$expiry", line.ExpiryDate.HasValue ? Text(line.ExpiryDate.Value) : (object)DBNull.Value);
        command.Parameters.AddWithValue("$quantity", line.QuantityReceived.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$cost", line.RatePaise);
        command.Parameters.AddWithValue("$received", Text(date));
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static void MoveBatch(SqliteConnection connection, SqliteTransaction transaction, long batchId, decimal delta, bool allowNegative)
    {
        decimal current;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT quantity FROM product_batch WHERE id = $id;";
            read.Parameters.AddWithValue("$id", batchId);
            var value = read.ExecuteScalar() ?? throw new InvalidOperationException("The batch does not exist.");
            current = decimal.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture);
        }

        var next = current + delta;
        if (next < 0 && !allowNegative)
            throw new InvalidOperationException("Stock cannot go below zero; choose an override if this is intended.");

        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE product_batch SET quantity = $quantity WHERE id = $id;";
        update.Parameters.AddWithValue("$quantity", next.ToString(CultureInfo.InvariantCulture));
        update.Parameters.AddWithValue("$id", batchId);
        update.ExecuteNonQuery();
    }

    private static void RecordMovement(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long productId,
        long? batchId,
        StockMovementType type,
        decimal quantity,
        string note)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO stock_movement (product_id, batch_id, movement_type, quantity, note, created_at)
            VALUES ($product, $batch, $type, $quantity, $note, $now);
            """;
        command.Parameters.AddWithValue("$product", productId);
        command.Parameters.AddWithValue("$batch", (object?)batchId ?? DBNull.Value);
        command.Parameters.AddWithValue("$type", (int)type);
        command.Parameters.AddWithValue("$quantity", quantity.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$note", note);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    private static void UpdateOrderAfterReceipt(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long orderId,
        IReadOnlyList<PurchaseDraftLine> received)
    {
        foreach (var line in received)
        {
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE purchase_order_line
                SET quantity_received = CAST(CAST(quantity_received AS REAL) + $quantity AS TEXT)
                WHERE order_id = $order AND product_id = $product AND CAST(quantity_received AS REAL) < CAST(quantity_ordered AS REAL);
                """;
            update.Parameters.AddWithValue("$quantity", (double)line.QuantityReceived);
            update.Parameters.AddWithValue("$order", orderId);
            update.Parameters.AddWithValue("$product", line.ProductId);
            update.ExecuteNonQuery();
        }

        using var close = connection.CreateCommand();
        close.Transaction = transaction;
        close.CommandText = """
            UPDATE purchase_order
            SET status = 1
            WHERE id = $order
              AND NOT EXISTS (SELECT 1 FROM purchase_order_line
                              WHERE order_id = $order
                                AND CAST(quantity_received AS REAL) < CAST(quantity_ordered AS REAL));
            """;
        close.Parameters.AddWithValue("$order", orderId);
        close.ExecuteNonQuery();
    }

    private static long InsertSupplierPayment(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long supplierId,
        string supplierName,
        DateOnly date,
        long amountPaise,
        CollectionMode mode,
        string reference,
        string note,
        string financialYear,
        Guid? clientToken,
        bool paidWithPurchase = false)
    {
        var number = PurchaseNumbering.SupplierReceipt(
            financialYear,
            NextSerial(connection, transaction, "supplier_payment_sequence", financialYear));

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO supplier_payment (receipt_number, supplier_id, supplier_name, payment_date, amount_paise,
                                          mode, reference, note, client_token, source, created_at)
            VALUES ($number, $supplier, $name, $date, $amount, $mode, $reference, $note, $token, $source, $now);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$number", number);
        command.Parameters.AddWithValue("$supplier", supplierId);
        command.Parameters.AddWithValue("$name", supplierName);
        command.Parameters.AddWithValue("$date", Text(date));
        command.Parameters.AddWithValue("$amount", amountPaise);
        command.Parameters.AddWithValue("$mode", (int)mode);
        command.Parameters.AddWithValue("$reference", reference);
        command.Parameters.AddWithValue("$note", note);
        command.Parameters.AddWithValue("$token", clientToken?.ToString("N") ?? string.Empty);
        command.Parameters.AddWithValue("$source", paidWithPurchase ? 1 : 0);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static bool TokenExists(SqliteConnection connection, SqliteTransaction transaction, Guid token)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM supplier_payment WHERE client_token = $token;";
        command.Parameters.AddWithValue("$token", token.ToString("N"));
        return Convert.ToInt64(command.ExecuteScalar() ?? 0L) > 0;
    }

    private static decimal ReturnedQuantity(SqliteConnection connection, SqliteTransaction transaction, long purchaseLineId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(SUM(CAST(quantity AS REAL)), 0) FROM purchase_return_line WHERE purchase_line_id = $line;";
        command.Parameters.AddWithValue("$line", purchaseLineId);
        return Convert.ToDecimal(command.ExecuteScalar() ?? 0.0);
    }

    private static string SupplierName(SqliteConnection connection, SqliteTransaction transaction, long supplierId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM supplier WHERE id = $id;";
        command.Parameters.AddWithValue("$id", supplierId);
        return Convert.ToString(command.ExecuteScalar())
               ?? throw new InvalidOperationException("Choose a supplier that exists.");
    }

    internal static int NextSerial(SqliteConnection connection, SqliteTransaction transaction, string table, string financialYear)
    {
        using var bump = connection.CreateCommand();
        bump.Transaction = transaction;
        bump.CommandText = $"""
            INSERT INTO {table} (financial_year, next_number) VALUES ($fy, 1)
            ON CONFLICT(financial_year) DO UPDATE SET next_number = next_number + 1;
            """;
        bump.Parameters.AddWithValue("$fy", financialYear);
        bump.ExecuteNonQuery();

        using var read = connection.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = $"SELECT next_number FROM {table} WHERE financial_year = $fy;";
        read.Parameters.AddWithValue("$fy", financialYear);
        return Convert.ToInt32(read.ExecuteScalar());
    }

    private static string Label(string label, DateOnly date) =>
        string.IsNullOrWhiteSpace(label) ? FinancialYear.Containing(date).Label : label;

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string UnitsLabel(decimal quantity) => quantity.ToString("0.###", CultureInfo.InvariantCulture);
}
