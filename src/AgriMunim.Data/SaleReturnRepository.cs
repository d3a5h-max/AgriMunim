using System.Globalization;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Billing;
using AgriMunim.Core.Business;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

public enum ReturnCondition
{
    Saleable = 1,
    Damaged = 2,
    Expired = 3
}

public enum SalesReturnSettlement
{
    UdhaarAdjustment = 1,
    CashRefund = 2
}

public sealed record SalesReturnDraft
{
    public long InvoiceId { get; init; }
    public DateOnly Date { get; init; }
    public string Reason { get; init; } = string.Empty;
    public ReturnCondition Condition { get; init; } = ReturnCondition.Saleable;
    public SalesReturnSettlement Settlement { get; init; } = SalesReturnSettlement.UdhaarAdjustment;
    public bool Restock { get; init; } = true;
    public bool AllowNegativeStock { get; init; }
    public string FinancialYearLabel { get; init; } = string.Empty;
    public IReadOnlyList<(long InvoiceLineId, decimal Quantity)> Quantities { get; init; } =
        Array.Empty<(long, decimal)>();
}

public sealed record SalesReturnLineRow(
    long Id,
    long ProductId,
    string ProductName,
    string BatchNumber,
    long? BatchId,
    decimal Quantity,
    long RatePaise,
    long TaxablePaise,
    long TaxPaise,
    long TotalPaise,
    decimal ReturnedQuantity);

public sealed record SalesReturnRow(
    long Id,
    string Number,
    long InvoiceId,
    string InvoiceNumber,
    DateOnly Date,
    string Reason,
    SalesReturnSettlement Settlement,
    long RefundPaise,
    long TotalPaise);

/// <summary>
/// Customer returns against a bill. A return posts a credit note: the credited amount leaves the
/// receivable either as money back (cash out) or as an Udhaar adjustment, and saleable goods go
/// back into their batch.
/// </summary>
public sealed class SaleReturnRepository
{
    private readonly AppDatabase _database;
    private readonly BillingRepository _billing;

    public SaleReturnRepository(AppDatabase database)
    {
        _database = database;
        _billing = new BillingRepository(database);
    }

    public SalesReturnRow Create(SalesReturnDraft draft)
    {
        var invoice = _billing.Get(draft.InvoiceId)
            ?? throw new InvalidOperationException("The invoice does not exist.");
        if (invoice.Status != InvoiceStatus.Active)
            throw new InvalidOperationException("A cancelled bill cannot be returned against.");

        var returns = draft.Quantities.Where(pair => pair.Quantity > 0).ToList();
        if (returns.Count == 0)
            throw new InvalidOperationException("Enter the quantity being returned.");

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        var financialYear = string.IsNullOrWhiteSpace(draft.FinancialYearLabel)
            ? FinancialYear.Containing(draft.Date).Label
            : draft.FinancialYearLabel;
        var number = SalesReturnNumbering.CreditNote(
            financialYear, NextSerial(connection, transaction, financialYear));

        var returnId = InsertReturn(connection, transaction, draft, invoice, number);

        long total = 0;
        foreach (var (lineId, quantity) in returns)
        {
            var line = invoice.Lines.FirstOrDefault(candidate => candidate.Id == lineId)
                ?? throw new InvalidOperationException("A line on this return is not part of the bill.");

            var alreadyReturned = ReturnedQuantity(connection, transaction, lineId);
            if (quantity > line.Quantity - alreadyReturned)
                throw new InvalidOperationException(
                    $"{line.Description}: only {UnitsText(line.Quantity - alreadyReturned)} can come back.");

            var taxable = (long)Math.Round(line.TaxablePaise * quantity / line.Quantity, MidpointRounding.AwayFromZero);
            var tax = (long)Math.Round(line.TaxPaise * quantity / line.Quantity, MidpointRounding.AwayFromZero);
            var lineTotal = taxable + tax;
            total += lineTotal;

            InsertLine(connection, transaction, returnId, line, draft.Condition, quantity, taxable, tax, lineTotal,
                draft.Restock && draft.Condition == ReturnCondition.Saleable);

            if (draft.Restock && draft.Condition == ReturnCondition.Saleable && line.BatchId is > 0)
            {
                RestockBatch(connection, transaction, line.BatchId.Value, quantity, draft.AllowNegativeStock);
            }

            RecordMovement(connection, transaction, line.ProductId, line.BatchId,
                draft.Condition == ReturnCondition.Saleable ? StockMovementType.SaleReturn : StockMovementType.Damage,
                draft.Condition == ReturnCondition.Saleable ? quantity : -quantity,
                $"Return {number} on bill {invoice.Number}: {draft.Reason}");
        }

        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE sale_return SET total_paise = $total WHERE id = $id;";
            update.Parameters.AddWithValue("$total", total);
            update.Parameters.AddWithValue("$id", returnId);
            update.ExecuteNonQuery();
        }

        var refund = 0L;
        if (draft.Settlement == SalesReturnSettlement.CashRefund)
        {
            refund = Math.Min(total, invoice.PaidPaise);
            if (refund <= 0)
                throw new InvalidOperationException(
                    "This bill has no money received to refund. Choose the Udhaar adjustment instead.");
        }

        using (var credit = connection.CreateCommand())
        {
            credit.Transaction = transaction;
            credit.CommandText = """
                UPDATE invoice SET credited_paise = credited_paise + $credit WHERE id = $invoice;
                UPDATE sale_return SET refund_paise = $refund WHERE id = $id;
                """;
            credit.Parameters.AddWithValue("$credit", total);
            credit.Parameters.AddWithValue("$invoice", invoice.Id);
            credit.Parameters.AddWithValue("$refund", refund);
            credit.Parameters.AddWithValue("$id", returnId);
            credit.ExecuteNonQuery();
        }

        transaction.Commit();
        return Get(returnId)!;
    }

    public SalesReturnRow? Get(long id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.id, r.number, r.invoice_id, i.number, r.return_date, r.reason,
                   r.settlement, r.refund_paise, r.total_paise
            FROM sale_return r JOIN invoice i ON i.id = r.invoice_id
            WHERE r.id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        using var rows = command.ExecuteReader();
        return rows.Read() ? Read(rows) : null;
    }

    /// <summary>How much of each bill line has already come back, keyed by invoice line id.</summary>
    public IReadOnlyDictionary<long, decimal> ReturnedByLine(long invoiceId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT l.invoice_line_id, COALESCE(SUM(CAST(l.quantity AS REAL)), 0)
            FROM sale_return_line l
            JOIN sale_return r ON r.id = l.return_id
            WHERE r.invoice_id = $id
            GROUP BY l.invoice_line_id;
            """;
        command.Parameters.AddWithValue("$id", invoiceId);
        using var rows = command.ExecuteReader();
        var sums = new Dictionary<long, decimal>();
        while (rows.Read()) sums[rows.GetInt64(0)] = Convert.ToDecimal(rows.GetDouble(1));
        return sums;
    }

    public IReadOnlyList<SalesReturnRow> ForInvoice(long invoiceId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.id, r.number, r.invoice_id, i.number, r.return_date, r.reason,
                   r.settlement, r.refund_paise, r.total_paise
            FROM sale_return r JOIN invoice i ON i.id = r.invoice_id
            WHERE r.invoice_id = $id ORDER BY r.id DESC;
            """;
        command.Parameters.AddWithValue("$id", invoiceId);
        using var rows = command.ExecuteReader();
        var list = new List<SalesReturnRow>();
        while (rows.Read()) list.Add(Read(rows));
        return list;
    }

    private static SalesReturnRow Read(SqliteDataReader rows) => new(
        rows.GetInt64(0),
        rows.GetString(1),
        rows.GetInt64(2),
        rows.GetString(3),
        DateOnly.ParseExact(rows.GetString(4), "yyyy-MM-dd", CultureInfo.InvariantCulture),
        rows.GetString(5),
        (SalesReturnSettlement)rows.GetInt32(6),
        rows.GetInt64(7),
        rows.GetInt64(8));

    private static long InsertReturn(
        SqliteConnection connection, SqliteTransaction transaction,
        SalesReturnDraft draft, Invoice invoice, string number)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO sale_return (number, invoice_id, customer_id, return_date, reason, settlement, refund_paise, total_paise, created_at)
            VALUES ($number, $invoice, $customer, $date, $reason, $settlement, 0, 0, $now);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$number", number);
        command.Parameters.AddWithValue("$invoice", invoice.Id);
        command.Parameters.AddWithValue("$customer", (object?)invoice.CustomerId ?? DBNull.Value);
        command.Parameters.AddWithValue("$date", draft.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$reason", draft.Reason.Trim());
        command.Parameters.AddWithValue("$settlement", (int)draft.Settlement);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static void InsertLine(
        SqliteConnection connection, SqliteTransaction transaction,
        long returnId, InvoiceLine line, ReturnCondition condition, decimal quantity,
        long taxable, long tax, long lineTotal, bool restocked)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO sale_return_line (return_id, invoice_line_id, product_id, batch_id, product_name,
                                          batch_number, condition, quantity, rate_paise, taxable_paise,
                                          tax_paise, total_paise, restocked)
            VALUES ($return, $line, $product, $batch, $name, $batchNo, $condition, $quantity, $rate,
                    $taxable, $tax, $total, $restocked);
            """;
        command.Parameters.AddWithValue("$return", returnId);
        command.Parameters.AddWithValue("$line", line.Id);
        command.Parameters.AddWithValue("$product", line.ProductId);
        command.Parameters.AddWithValue("$batch", (object?)line.BatchId ?? DBNull.Value);
        command.Parameters.AddWithValue("$name", line.Description);
        command.Parameters.AddWithValue("$batchNo", line.BatchNumber);
        command.Parameters.AddWithValue("$condition", (int)condition);
        command.Parameters.AddWithValue("$quantity", quantity.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$rate", line.RatePaise);
        command.Parameters.AddWithValue("$taxable", taxable);
        command.Parameters.AddWithValue("$tax", tax);
        command.Parameters.AddWithValue("$total", lineTotal);
        command.Parameters.AddWithValue("$restocked", restocked ? 1 : 0);
        command.ExecuteNonQuery();
    }

    private static void RestockBatch(SqliteConnection connection, SqliteTransaction transaction, long batchId,
        decimal quantity, bool allowNegativeStock)
    {
        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE product_batch SET quantity = quantity + $qty WHERE id = $id;";
        update.Parameters.AddWithValue("$qty", UnitsText(quantity));
        update.Parameters.AddWithValue("$id", batchId);
        update.ExecuteNonQuery();
    }

    private static decimal ReturnedQuantity(SqliteConnection connection, SqliteTransaction transaction, long lineId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(SUM(CAST(quantity AS REAL)), 0) FROM sale_return_line WHERE invoice_line_id = $line;";
        command.Parameters.AddWithValue("$line", lineId);
        return Convert.ToDecimal(command.ExecuteScalar());
    }

    private static int NextSerial(SqliteConnection connection, SqliteTransaction transaction, string financialYear)
    {
        using var bump = connection.CreateCommand();
        bump.Transaction = transaction;
        bump.CommandText = """
            INSERT INTO sale_return_sequence (financial_year, next_number) VALUES ($fy, 1)
            ON CONFLICT(financial_year) DO UPDATE SET next_number = next_number + 1;
            """;
        bump.Parameters.AddWithValue("$fy", financialYear);
        bump.ExecuteNonQuery();

        using var read = connection.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = "SELECT next_number FROM sale_return_sequence WHERE financial_year = $fy;";
        read.Parameters.AddWithValue("$fy", financialYear);
        return Convert.ToInt32(read.ExecuteScalar());
    }

    private static void RecordMovement(
        SqliteConnection connection, SqliteTransaction transaction,
        long productId, long? batchId, StockMovementType type, decimal quantity, string note)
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
        command.Parameters.AddWithValue("$quantity", UnitsText(quantity));
        command.Parameters.AddWithValue("$note", note);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    private static string UnitsText(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
