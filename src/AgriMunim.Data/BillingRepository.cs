using System.Globalization;
using AgriMunim.Core.Billing;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

public sealed record BillLineRequest(long ProductId, decimal Quantity, long RatePaise, long DiscountPaise);

/// <summary>One method's share of the money received at billing time (Business Rules §7.3).</summary>
public sealed record BillPayment(CollectionMode Mode, long AmountPaise);

public sealed class InvoiceDraft
{
    public DateOnly Date { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public long? CustomerId { get; init; }
    public string CustomerName { get; init; } = "Walk-in customer";
    public bool InterState { get; init; }
    public bool TaxApplicable { get; init; } = true;
    public string Prefix { get; init; } = "INV";
    public string FinancialYearLabel { get; init; } = "2026-27";
    public PaymentMode PaymentMode { get; init; } = PaymentMode.Cash;
    public long PaidPaise { get; init; }

    /// <summary>Split payment rows. When empty the whole paid amount is one payment in <see cref="PaymentMode"/>.</summary>
    public IReadOnlyList<BillPayment> Payments { get; init; } = Array.Empty<BillPayment>();

    /// <summary>Custom due date for the Udhaar part. Defaults to the invoice date (due on receipt).</summary>
    public DateOnly? DueDate { get; init; }

    public bool AllowNegativeStock { get; init; }
    public IReadOnlyList<BillLineRequest> Lines { get; init; } = Array.Empty<BillLineRequest>();
}

public sealed record InvoiceSummary(
    long Id,
    string Number,
    DateOnly Date,
    string CustomerName,
    long GrandTotalPaise,
    long PaidPaise,
    PaymentMode PaymentMode,
    InvoiceStatus Status)
{
    public long BalancePaise => GrandTotalPaise - PaidPaise;
}

/// <summary>
/// Saves a sale as one business operation: number, header, lines, stock deduction and movement
/// log all commit together or not at all (Business Rules §13).
/// </summary>
public sealed class BillingRepository
{
    private readonly AppDatabase _database;

    public BillingRepository(AppDatabase database) => _database = database;

    public Invoice Save(InvoiceDraft draft)
    {
        if (draft.Lines.Count == 0) throw new InvalidOperationException("An invoice needs at least one line.");

        var today = DateOnly.FromDateTime(DateTime.Today);

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        var invoiceLines = new List<InvoiceLine>();
        var deductions = new List<(long BatchId, decimal Quantity, string BatchNumber, long ProductId)>();

        foreach (var request in draft.Lines)
        {
            var product = ReadProduct(connection, transaction, request.ProductId)
                ?? throw new InvalidOperationException("A product on this bill no longer exists.");

            var batches = ReadBatches(connection, transaction, product.Id);
            var saleable = ExpiryRules.PickFefo(batches, today);

            var available = saleable.Sum(batch => batch.Quantity);
            if (available < request.Quantity && !draft.AllowNegativeStock)
            {
                throw new InvalidOperationException(
                    $"Only {available.ToString("0.###", CultureInfo.InvariantCulture)} {Units.Label(product.Unit)} of {product.Name} is saleable.");
            }

            var remaining = request.Quantity;
            if (saleable.Count == 0)
            {
                if (!draft.AllowNegativeStock)
                    throw new InvalidOperationException($"{product.Name} has no saleable batch.");

                invoiceLines.Add(BuildLine(request, product, null, string.Empty, remaining, draft));
                continue;
            }

            foreach (var batch in saleable)
            {
                if (remaining <= 0) break;

                var take = Math.Min(batch.Quantity, remaining);
                if (take <= 0) continue;

                invoiceLines.Add(BuildLine(request, product, batch.Id, batch.BatchNumber, take, draft));
                deductions.Add((batch.Id, take, batch.BatchNumber, product.Id));
                remaining -= take;
            }

            if (remaining > 0)
            {
                invoiceLines.Add(BuildLine(request, product, null, string.Empty, remaining, draft));
            }
        }

        var totals = InvoiceCalculator.Total(invoiceLines.Select(line =>
            new LineTotals(
                line.TaxablePaise + line.DiscountPaise,
                line.DiscountPaise,
                line.TaxablePaise,
                line.CgstPaise,
                line.SgstPaise,
                line.IgstPaise,
                line.LineTotalPaise)));

        CheckPayment(draft, totals.GrandTotalPaise);

        var serial = NextSerial(connection, transaction, draft.FinancialYearLabel);
        var number = InvoiceNumbering.Format(draft.Prefix, draft.FinancialYearLabel, serial);

        var invoiceId = InsertInvoice(connection, transaction, draft, number, totals);

        foreach (var line in invoiceLines)
            InsertLine(connection, transaction, invoiceId, line);

        InsertPayments(connection, transaction, invoiceId, draft);

        foreach (var (batchId, quantity, batchNumber, productId) in deductions)
        {
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE product_batch SET quantity = quantity - $qty WHERE id = $id;";
            update.Parameters.AddWithValue("$qty", Text(quantity));
            update.Parameters.AddWithValue("$id", batchId);
            update.ExecuteNonQuery();

            RecordMovement(connection, transaction, productId, batchId, StockMovementType.Sale, -quantity,
                $"Invoice {number} {batchNumber}".Trim());
        }

        transaction.Commit();

        return Get(invoiceId)!;
    }

    public IReadOnlyList<InvoiceSummary> Recent(int limit = 50)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, number, invoice_date, customer_name, grand_total_paise, paid_paise, payment_mode, status
            FROM invoice ORDER BY id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var list = new List<InvoiceSummary>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            list.Add(new InvoiceSummary(
                rows.GetInt64(0),
                rows.GetString(1),
                DateOnly.ParseExact(rows.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                rows.GetString(3),
                rows.GetInt64(4),
                rows.GetInt64(5),
                (PaymentMode)rows.GetInt32(6),
                (InvoiceStatus)rows.GetInt32(7)));
        }
        return list;
    }

    public Invoice? Get(long invoiceId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, number, invoice_date, customer_id, customer_name, inter_state, sub_total_paise,
                   discount_paise, taxable_paise, cgst_paise, sgst_paise, igst_paise, round_off_paise,
                   grand_total_paise, paid_paise, payment_mode, status, cancel_reason, credited_paise
            FROM invoice WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", invoiceId);

        Invoice? invoice = null;
        using (var rows = command.ExecuteReader())
        {
            if (!rows.Read()) return null;
            invoice = new Invoice
            {
                Id = rows.GetInt64(0),
                Number = rows.GetString(1),
                InvoiceDate = DateOnly.ParseExact(rows.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                CustomerId = rows.IsDBNull(3) ? null : rows.GetInt64(3),
                CustomerName = rows.GetString(4),
                InterState = rows.GetInt32(5) == 1,
                SubTotalPaise = rows.GetInt64(6),
                DiscountPaise = rows.GetInt64(7),
                TaxablePaise = rows.GetInt64(8),
                CgstPaise = rows.GetInt64(9),
                SgstPaise = rows.GetInt64(10),
                IgstPaise = rows.GetInt64(11),
                RoundOffPaise = rows.GetInt64(12),
                GrandTotalPaise = rows.GetInt64(13),
                PaidPaise = rows.GetInt64(14),
                PaymentMode = (PaymentMode)rows.GetInt32(15),
                Status = (InvoiceStatus)rows.GetInt32(16),
                CancelReason = rows.GetString(17),
                CreditedPaise = rows.GetInt64(18)
            };
        }

        invoice.Lines = ReadLines(connection, invoiceId);
        return invoice;
    }

    /// <summary>Cancelling keeps the number and the record, restores stock and logs the reversal.</summary>
    public void Cancel(long invoiceId, string reason)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        string number;
        int status;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT number, status FROM invoice WHERE id = $id;";
            read.Parameters.AddWithValue("$id", invoiceId);
            using var rows = read.ExecuteReader();
            if (!rows.Read()) throw new InvalidOperationException("The invoice does not exist.");
            number = rows.GetString(0);
            status = rows.GetInt32(1);
        }

        if (status == (int)InvoiceStatus.Cancelled)
            throw new InvalidOperationException("This invoice is already cancelled.");

        foreach (var line in ReadLines(connection, invoiceId, transaction))
        {
            if (line.BatchId is null) continue;

            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE product_batch SET quantity = quantity + $qty WHERE id = $id;";
            update.Parameters.AddWithValue("$qty", Text(line.Quantity));
            update.Parameters.AddWithValue("$id", line.BatchId);
            update.ExecuteNonQuery();

            RecordMovement(connection, transaction, line.ProductId, line.BatchId, StockMovementType.Adjustment,
                line.Quantity, $"Invoice {number} cancelled: {reason}");
        }

        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE invoice SET status = $status, cancel_reason = $reason WHERE id = $id;";
            update.Parameters.AddWithValue("$status", (int)InvoiceStatus.Cancelled);
            update.Parameters.AddWithValue("$reason", reason);
            update.Parameters.AddWithValue("$id", invoiceId);
            update.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static InvoiceLine BuildLine(
        BillLineRequest request,
        Product product,
        long? batchId,
        string batchNumber,
        decimal quantity,
        InvoiceDraft draft)
    {
        var totals = InvoiceCalculator.Line(
            new DraftLine(request.RatePaise, quantity, request.DiscountPaise, product.GstRatePercent),
            draft.InterState,
            draft.TaxApplicable);

        return new InvoiceLine
        {
            ProductId = product.Id,
            BatchId = batchId,
            Description = product.Name,
            BatchNumber = batchNumber,
            Quantity = quantity,
            Unit = product.Unit,
            RatePaise = request.RatePaise,
            DiscountPaise = totals.DiscountPaise,
            GstRatePercent = product.GstRatePercent,
            TaxablePaise = totals.TaxablePaise,
            CgstPaise = totals.CgstPaise,
            SgstPaise = totals.SgstPaise,
            IgstPaise = totals.IgstPaise
        };
    }

    private static int NextSerial(SqliteConnection connection, SqliteTransaction transaction, string financialYear)
    {
        using var bump = connection.CreateCommand();
        bump.Transaction = transaction;
        bump.CommandText = """
            INSERT INTO invoice_sequence (financial_year, next_number) VALUES ($fy, 1)
            ON CONFLICT(financial_year) DO UPDATE SET next_number = next_number + 1;
            """;
        bump.Parameters.AddWithValue("$fy", financialYear);
        bump.ExecuteNonQuery();

        using var read = connection.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = "SELECT next_number FROM invoice_sequence WHERE financial_year = $fy;";
        read.Parameters.AddWithValue("$fy", financialYear);
        return Convert.ToInt32(read.ExecuteScalar());
    }

    private static long InsertInvoice(
        SqliteConnection connection,
        SqliteTransaction transaction,
        InvoiceDraft draft,
        string number,
        InvoiceTotals totals)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO invoice (number, invoice_date, customer_id, customer_name, inter_state, sub_total_paise,
                                 discount_paise, taxable_paise, cgst_paise, sgst_paise, igst_paise, round_off_paise,
                                 grand_total_paise, paid_paise, payment_mode, due_date, status, created_at)
            VALUES ($number, $date, $customer, $name, $inter, $sub, $discount, $taxable, $cgst, $sgst, $igst,
                    $round, $grand, $paid, $mode, $due, 0, $now);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$number", number);
        command.Parameters.AddWithValue("$date", draft.Date.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$customer", (object?)draft.CustomerId ?? DBNull.Value);
        command.Parameters.AddWithValue("$name", draft.CustomerName);
        command.Parameters.AddWithValue("$inter", draft.InterState ? 1 : 0);
        command.Parameters.AddWithValue("$sub", totals.SubTotalPaise);
        command.Parameters.AddWithValue("$discount", totals.DiscountPaise);
        command.Parameters.AddWithValue("$taxable", totals.TaxablePaise);
        command.Parameters.AddWithValue("$cgst", totals.CgstPaise);
        command.Parameters.AddWithValue("$sgst", totals.SgstPaise);
        command.Parameters.AddWithValue("$igst", totals.IgstPaise);
        command.Parameters.AddWithValue("$round", totals.RoundOffPaise);
        command.Parameters.AddWithValue("$grand", totals.GrandTotalPaise);
        command.Parameters.AddWithValue("$paid", draft.PaidPaise);
        command.Parameters.AddWithValue("$mode", (int)draft.PaymentMode);
        command.Parameters.AddWithValue("$due", draft.DueDate.HasValue ? draft.DueDate.Value.ToString("yyyy-MM-dd") : (object)DBNull.Value);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static void CheckPayment(InvoiceDraft draft, long grandTotalPaise)
    {
        if (draft.PaidPaise < 0)
            throw new InvalidOperationException("The amount received cannot be negative.");
        if (draft.PaidPaise > grandTotalPaise)
            throw new InvalidOperationException(
                $"The amount received cannot be more than the bill total of ₹{Amount.Format(grandTotalPaise)}.");

        foreach (var payment in draft.Payments)
            if (payment.AmountPaise <= 0)
                throw new InvalidOperationException("Every split payment must be more than zero.");

        if (draft.Payments.Count > 0)
        {
            var sum = draft.Payments.Sum(payment => payment.AmountPaise);
            if (sum != draft.PaidPaise)
                throw new InvalidOperationException(
                    $"The split payments add up to ₹{Amount.Format(sum)} but the amount received is ₹{Amount.Format(draft.PaidPaise)}.");
        }
    }

    private static void InsertPayments(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long invoiceId,
        InvoiceDraft draft)
    {
        if (draft.PaidPaise <= 0) return;

        var payments = draft.Payments.Count > 0
            ? draft.Payments
            : new[] { new BillPayment(ToCollectionMode(draft.PaymentMode), draft.PaidPaise) };

        foreach (var payment in payments)
        {
            var paymentId = PaymentRepository.InsertPayment(
                connection,
                transaction,
                draft.CustomerId,
                draft.CustomerName,
                draft.Date,
                payment.AmountPaise,
                payment.Mode,
                string.Empty,
                $"Billing payment for invoice {invoiceId}",
                draft.FinancialYearLabel,
                billedAtCounter: true);

            PaymentRepository.InsertAllocation(connection, transaction, paymentId, invoiceId, payment.AmountPaise);
        }    }

    private static CollectionMode ToCollectionMode(PaymentMode mode) => mode switch
    {
        PaymentMode.Upi => CollectionMode.Upi,
        PaymentMode.Card => CollectionMode.Card,
        _ => CollectionMode.Cash
    };

    private static void InsertLine(SqliteConnection connection, SqliteTransaction transaction, long invoiceId, InvoiceLine line)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO invoice_line (invoice_id, product_id, batch_id, description, batch_number, quantity, unit,
                                      rate_paise, discount_paise, gst_rate, taxable_paise, cgst_paise, sgst_paise, igst_paise)
            VALUES ($invoice, $product, $batch, $description, $number, $qty, $unit, $rate, $discount, $gst,
                    $taxable, $cgst, $sgst, $igst);
            """;
        command.Parameters.AddWithValue("$invoice", invoiceId);
        command.Parameters.AddWithValue("$product", line.ProductId);
        command.Parameters.AddWithValue("$batch", (object?)line.BatchId ?? DBNull.Value);
        command.Parameters.AddWithValue("$description", line.Description);
        command.Parameters.AddWithValue("$number", line.BatchNumber);
        command.Parameters.AddWithValue("$qty", Text(line.Quantity));
        command.Parameters.AddWithValue("$unit", (int)line.Unit);
        command.Parameters.AddWithValue("$rate", line.RatePaise);
        command.Parameters.AddWithValue("$discount", line.DiscountPaise);
        command.Parameters.AddWithValue("$gst", Text(line.GstRatePercent));
        command.Parameters.AddWithValue("$taxable", line.TaxablePaise);
        command.Parameters.AddWithValue("$cgst", line.CgstPaise);
        command.Parameters.AddWithValue("$sgst", line.SgstPaise);
        command.Parameters.AddWithValue("$igst", line.IgstPaise);
        command.ExecuteNonQuery();
    }

    private static List<InvoiceLine> ReadLines(SqliteConnection connection, long invoiceId, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, product_id, batch_id, description, batch_number, quantity, unit, rate_paise, discount_paise,
                   gst_rate, taxable_paise, cgst_paise, sgst_paise, igst_paise
            FROM invoice_line WHERE invoice_id = $id ORDER BY id;
            """;
        command.Parameters.AddWithValue("$id", invoiceId);

        var lines = new List<InvoiceLine>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            lines.Add(new InvoiceLine
            {
                Id = rows.GetInt64(0),
                ProductId = rows.GetInt64(1),
                BatchId = rows.IsDBNull(2) ? null : rows.GetInt64(2),
                Description = rows.GetString(3),
                BatchNumber = rows.GetString(4),
                Quantity = ParseNumber(rows.GetString(5)),
                Unit = (MeasurementUnit)rows.GetInt32(6),
                RatePaise = rows.GetInt64(7),
                DiscountPaise = rows.GetInt64(8),
                GstRatePercent = ParseNumber(rows.GetString(9)),
                TaxablePaise = rows.GetInt64(10),
                CgstPaise = rows.GetInt64(11),
                SgstPaise = rows.GetInt64(12),
                IgstPaise = rows.GetInt64(13)
            });
        }
        return lines;
    }

    private static Product? ReadProduct(SqliteConnection connection, SqliteTransaction transaction, long productId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, name, brand, category, unit, hsn_code, gst_rate, mrp_paise, purchase_price_paise,
                   selling_price_paise, minimum_stock, requires_batch, is_active
            FROM product WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", productId);
        using var rows = command.ExecuteReader();
        if (!rows.Read()) return null;

        return new Product
        {
            Id = rows.GetInt64(0),
            Name = rows.GetString(1),
            Brand = rows.GetString(2),
            Category = rows.GetString(3),
            Unit = (MeasurementUnit)rows.GetInt32(4),
            HsnCode = rows.GetString(5),
            GstRatePercent = ParseNumber(rows.GetString(6)),
            MrpPaise = rows.GetInt64(7),
            PurchasePricePaise = rows.GetInt64(8),
            SellingPricePaise = rows.GetInt64(9),
            MinimumStock = ParseNumber(rows.GetString(10)),
            RequiresBatch = rows.GetInt32(11) == 1,
            IsActive = rows.GetInt32(12) == 1
        };
    }

    private static List<ProductBatch> ReadBatches(SqliteConnection connection, SqliteTransaction transaction, long productId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, product_id, batch_number, manufacture_date, expiry_date, quantity, cost_paise, state, received_at
            FROM product_batch WHERE product_id = $id;
            """;
        command.Parameters.AddWithValue("$id", productId);

        var batches = new List<ProductBatch>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            batches.Add(new ProductBatch
            {
                Id = rows.GetInt64(0),
                ProductId = rows.GetInt64(1),
                BatchNumber = rows.GetString(2),
                ManufactureDate = rows.IsDBNull(3) ? null : DateOnly.ParseExact(rows.GetString(3), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                ExpiryDate = rows.IsDBNull(4) ? null : DateOnly.ParseExact(rows.GetString(4), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Quantity = ParseNumber(rows.GetString(5)),
                CostPaise = rows.GetInt64(6),
                State = (BatchState)rows.GetInt32(7),
                ReceivedAt = DateTime.Parse(rows.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            });
        }
        return batches;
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
            VALUES ($product, $batch, $type, $qty, $note, $now);
            """;
        command.Parameters.AddWithValue("$product", productId);
        command.Parameters.AddWithValue("$batch", (object?)batchId ?? DBNull.Value);
        command.Parameters.AddWithValue("$type", (int)type);
        command.Parameters.AddWithValue("$qty", Text(quantity));
        command.Parameters.AddWithValue("$note", note);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static decimal ParseNumber(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
