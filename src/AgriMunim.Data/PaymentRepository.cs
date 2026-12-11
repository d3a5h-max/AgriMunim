using System.Globalization;
using AgriMunim.Core.Billing;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

/// <summary>
/// A repayment the owner is recording. Without <see cref="Allocations"/> the oldest outstanding
/// invoice is settled first; with them, those exact amounts are used.
/// </summary>
public sealed record RepaymentDraft
{
    public long CustomerId { get; init; }
    public string CustomerName { get; init; } = string.Empty;
    public DateOnly Date { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public long AmountPaise { get; init; }
    public CollectionMode Mode { get; init; } = CollectionMode.Cash;
    public string Reference { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public string Prefix { get; init; } = "RCPT";
    public string FinancialYearLabel { get; init; } = string.Empty;

    /// <summary>Submission id, so a double click or restart cannot record the same money twice (Business Rules §7).</summary>
    public Guid ClientToken { get; init; } = Guid.NewGuid();

    public IReadOnlyList<PaymentAllocation>? Allocations { get; init; }
}

/// <summary>Filters of the customer Udhaar table (UI Specification §9.2).</summary>
public enum UdhaarFilter
{
    All = 0,
    Outstanding = 1,
    Overdue = 2,
    RecentlyPaid = 3
}

public sealed record UdhaarOverview(
    long OutstandingPaise,
    long OverduePaise,
    long CollectedTodayPaise,
    int CustomerCount);

public sealed record UdhaarCustomerRow(
    long CustomerId,
    string Name,
    string Mobile,
    long OutstandingPaise,
    DateOnly? LastPaymentDate,
    DateOnly? OldestDueDate,
    bool IsOverdue);

public sealed record StatementRow(
    DateOnly Date,
    string Description,
    long DebitPaise,
    long CreditPaise,
    long BalancePaise);

/// <summary>
/// Customer credit: outstanding invoices, repayments and their allocation, and the statement.
/// A repayment is one transaction: the receipt, its allocations and every invoice balance move
/// together or not at all.
/// </summary>
public sealed class PaymentRepository
{
    private const int RecentPaidDays = 30;

    private readonly AppDatabase _database;

    public PaymentRepository(AppDatabase database) => _database = database;

    public IReadOnlyList<OutstandingInvoice> Outstanding(long customerId)
    {
        using var connection = _database.Open();
        return Outstanding(connection, null, customerId);
    }

    public UdhaarOverview Overview(DateOnly today)
    {
        using var connection = _database.Open();

        using var summary = connection.CreateCommand();
        summary.CommandText = """
            SELECT
                COALESCE(SUM(grand_total_paise - paid_paise - credited_paise), 0),
                COALESCE(SUM(CASE WHEN due_date IS NOT NULL AND due_date < $today
                                  THEN grand_total_paise - paid_paise - credited_paise ELSE 0 END), 0),
                COUNT(DISTINCT customer_id)
            FROM invoice
            WHERE status = 0 AND grand_total_paise - paid_paise - credited_paise > 0;
            """;
        summary.Parameters.AddWithValue("$today", Text(today));

        long outstanding = 0, overdue = 0;
        var customers = 0;
        using (var rows = summary.ExecuteReader())
        {
            if (rows.Read())
            {
                outstanding = rows.GetInt64(0);
                overdue = rows.GetInt64(1);
                customers = rows.IsDBNull(2) ? 0 : rows.GetInt32(2);
            }
        }

        using var collected = connection.CreateCommand();
        collected.CommandText = "SELECT COALESCE(SUM(amount_paise), 0) FROM payment WHERE payment_date = $today;";
        collected.Parameters.AddWithValue("$today", Text(today));
        var todayPaise = Convert.ToInt64(collected.ExecuteScalar() ?? 0L);

        return new UdhaarOverview(outstanding, overdue, todayPaise, customers);
    }

    public IReadOnlyList<UdhaarCustomerRow> Customers(UdhaarFilter filter, DateOnly today)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.id,
                   c.name,
                   c.mobile,
                   COALESCE(SUM(i.grand_total_paise - i.paid_paise - i.credited_paise), 0) AS outstanding,
                   (SELECT MAX(p.payment_date) FROM payment p WHERE p.customer_id = c.id) AS last_payment,
                   MIN(CASE WHEN i.grand_total_paise - i.paid_paise - i.credited_paise > 0 THEN i.due_date END) AS oldest_due
            FROM customer c
            LEFT JOIN invoice i
                   ON i.customer_id = c.id
                  AND i.status = 0
                  AND i.grand_total_paise - i.paid_paise - i.credited_paise > 0
            WHERE c.is_active = 1
            GROUP BY c.id
            ORDER BY outstanding DESC, c.name;
            """;

        var rows = new List<UdhaarCustomerRow>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var lastPayment = reader.IsDBNull(4)
                ? (DateOnly?)null
                : DateOnly.ParseExact(reader.GetString(4), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var oldestDue = reader.IsDBNull(5)
                ? (DateOnly?)null
                : DateOnly.ParseExact(reader.GetString(5), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var outstanding = reader.GetInt64(3);
            var isOverdue = outstanding > 0 && oldestDue.HasValue && oldestDue.Value < today;

            rows.Add(new UdhaarCustomerRow(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                outstanding,
                lastPayment,
                oldestDue,
                isOverdue));
        }

        return filter switch
        {
            UdhaarFilter.Outstanding => rows.Where(row => row.OutstandingPaise > 0).ToList(),
            UdhaarFilter.Overdue => rows.Where(row => row.IsOverdue).ToList(),
            UdhaarFilter.RecentlyPaid => rows
                .Where(row => row.LastPaymentDate.HasValue
                              && row.LastPaymentDate.Value >= today.AddDays(-RecentPaidDays))
                .ToList(),
            _ => rows
        };
    }

    public IReadOnlyList<Payment> History(long customerId, int limit = 50)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, receipt_number, payment_date, amount_paise, mode, reference, note
            FROM payment
            WHERE customer_id = $customer
            ORDER BY payment_date DESC, id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$customer", customerId);
        command.Parameters.AddWithValue("$limit", limit);

        var payments = new List<Payment>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                payments.Add(new Payment
                {
                    Id = reader.GetInt64(0),
                    ReceiptNumber = reader.GetString(1),
                    CustomerId = customerId,
                    CustomerName = string.Empty,
                    Date = DateOnly.ParseExact(reader.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    AmountPaise = reader.GetInt64(3),
                    Mode = (CollectionMode)reader.GetInt32(4),
                    Reference = reader.GetString(5),
                    Note = reader.GetString(6)
                });
            }
        }

        foreach (var payment in payments)
            LoadAllocations(connection, payment);

        return payments;
    }

    public Payment Save(RepaymentDraft draft)
    {
        if (draft.AmountPaise <= 0)
            throw new ArgumentOutOfRangeException(nameof(draft), "A repayment must be more than zero.");
        if (draft.CustomerId <= 0)
            throw new InvalidOperationException("Choose the customer this money came from.");

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        if (TokenExists(connection, transaction, draft.ClientToken))
            throw new InvalidOperationException("This repayment has already been recorded.");

        var outstanding = Outstanding(connection, transaction, draft.CustomerId);
        var allocations = draft.Allocations is null
            ? UdhaarAllocator.OldestFirst(draft.AmountPaise, outstanding)
            : Checked(draft, outstanding);

        var financialYear = string.IsNullOrWhiteSpace(draft.FinancialYearLabel)
            ? FinancialYear.Containing(draft.Date).Label
            : draft.FinancialYearLabel;

        var payment = new Payment
        {
            CustomerId = draft.CustomerId,
            CustomerName = draft.CustomerName,
            Date = draft.Date,
            AmountPaise = draft.AmountPaise,
            Mode = draft.Mode,
            Reference = draft.Reference.Trim(),
            Note = draft.Note.Trim()
        };
        payment.Allocations.AddRange(allocations);

        payment.Id = InsertPayment(
            connection,
            transaction,
            draft.CustomerId,
            draft.CustomerName,
            draft.Date,
            draft.AmountPaise,
            draft.Mode,
            payment.Reference,
            payment.Note,
            financialYear,
            draft.ClientToken);
        payment.ReceiptNumber = ReceiptOf(connection, transaction, payment.Id);

        foreach (var allocation in allocations)
        {
            InsertAllocation(connection, transaction, payment.Id, allocation.InvoiceId, allocation.AmountPaise);

            using var settle = connection.CreateCommand();
            settle.Transaction = transaction;
            settle.CommandText = """
                UPDATE invoice
                SET paid_paise = paid_paise + $amount,
                    payment_mode = $mode
                WHERE id = $invoice;
                """;
            settle.Parameters.AddWithValue("$amount", allocation.AmountPaise);
            settle.Parameters.AddWithValue("$mode", (int)draft.Mode);
            settle.Parameters.AddWithValue("$invoice", allocation.InvoiceId);
            settle.ExecuteNonQuery();
        }

        transaction.Commit();
        return payment;
    }

    /// <summary>Writes the receipt row and its number. Shared with billing, which records the money taken at the counter.</summary>
    internal static long InsertPayment(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long? customerId,
        string customerName,
        DateOnly date,
        long amountPaise,
        CollectionMode mode,
        string reference,
        string note,
        string financialYear,
        Guid? clientToken = null,
        bool billedAtCounter = false)
    {
        var label = string.IsNullOrWhiteSpace(financialYear)
            ? FinancialYear.Containing(date).Label
            : financialYear;
        var number = ReceiptNumbering.Format(label, NextReceiptSerial(connection, transaction, label));

        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO payment
                (receipt_number, customer_id, customer_name, payment_date, amount_paise, mode, reference, note,
                 client_token, source, created_at)
            VALUES ($number, $customer, $name, $date, $amount, $mode, $reference, $note,
                    $token, $source, $created);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValue("$number", number);
        insert.Parameters.AddWithValue("$customer", (object?)customerId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$name", customerName ?? string.Empty);
        insert.Parameters.AddWithValue("$date", Text(date));
        insert.Parameters.AddWithValue("$amount", amountPaise);
        insert.Parameters.AddWithValue("$mode", (int)mode);
        insert.Parameters.AddWithValue("$reference", reference ?? string.Empty);
        insert.Parameters.AddWithValue("$note", note ?? string.Empty);
        insert.Parameters.AddWithValue("$token", clientToken?.ToString("N") ?? string.Empty);
        insert.Parameters.AddWithValue("$source", billedAtCounter ? 1 : 0);
        insert.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(insert.ExecuteScalar());
    }

    internal static void InsertAllocation(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long paymentId,
        long invoiceId,
        long amountPaise)
    {
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO payment_allocation (payment_id, invoice_id, amount_paise)
            VALUES ($payment, $invoice, $amount);
            """;
        insert.Parameters.AddWithValue("$payment", paymentId);
        insert.Parameters.AddWithValue("$invoice", invoiceId);
        insert.Parameters.AddWithValue("$amount", amountPaise);
        insert.ExecuteNonQuery();
    }

    private static string ReceiptOf(SqliteConnection connection, SqliteTransaction transaction, long paymentId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT receipt_number FROM payment WHERE id = $id;";
        command.Parameters.AddWithValue("$id", paymentId);
        return Convert.ToString(command.ExecuteScalar()) ?? string.Empty;
    }

    /// <summary>Every invoice and payment of a customer in date order with a running balance (Udhaar §4.5).</summary>
    public IReadOnlyList<StatementRow> Statement(long customerId, DateOnly? from = null, DateOnly? to = null)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT invoice_date, 'Invoice ' || number, grand_total_paise, invoice_date || ':' || id
            FROM invoice
            WHERE customer_id = $customer AND status = 0
            UNION ALL
            SELECT payment_date, 'Payment ' || receipt_number, -amount_paise, payment_date || ':' || id
            FROM payment
            WHERE customer_id = $customer
            UNION ALL
            SELECT return_date, 'Credit note ' || number, -total_paise, return_date || ':' || id + 1000000000
            FROM sale_return
            WHERE customer_id = $customer
            ORDER BY 4;
            """;
        command.Parameters.AddWithValue("$customer", customerId);

        var raw = new List<(DateOnly Date, string Description, long Amount)>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var date = DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (from.HasValue && date < from.Value) continue;
                if (to.HasValue && date > to.Value) continue;
                raw.Add((date, reader.GetString(1), reader.GetInt64(2)));
            }
        }

        var opening = 0L;
        if (from.HasValue)
        {
            using var before = connection.CreateCommand();
            before.CommandText = """
                SELECT COALESCE((SELECT SUM(grand_total_paise) FROM invoice
                                 WHERE customer_id = $customer AND status = 0 AND invoice_date < $from), 0)
                     - COALESCE((SELECT SUM(amount_paise) FROM payment
                                 WHERE customer_id = $customer AND payment_date < $from), 0)
                     - COALESCE((SELECT SUM(total_paise) FROM sale_return
                                 WHERE customer_id = $customer AND return_date < $from), 0);
                """;
            before.Parameters.AddWithValue("$customer", customerId);
            before.Parameters.AddWithValue("$from", Text(from.Value));
            opening = Convert.ToInt64(before.ExecuteScalar() ?? 0L);
        }

        var statement = new List<StatementRow>();
        var balance = opening;
        foreach (var row in raw)
        {
            balance += row.Amount;
            statement.Add(row.Amount >= 0
                ? new StatementRow(row.Date, row.Description, row.Amount, 0, balance)
                : new StatementRow(row.Date, row.Description, 0, -row.Amount, balance));
        }

        return statement;
    }

    public long TotalOutstanding(long customerId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(SUM(grand_total_paise - paid_paise), 0)
            FROM invoice
            WHERE customer_id = $customer AND status = 0 AND grand_total_paise - paid_paise - credited_paise > 0;
            """;
        command.Parameters.AddWithValue("$customer", customerId);
        return Convert.ToInt64(command.ExecuteScalar() ?? 0L);
    }

    private static IReadOnlyList<PaymentAllocation> Checked(RepaymentDraft draft, IReadOnlyList<OutstandingInvoice> outstanding)
    {
        var allocations = draft.Allocations!;
        UdhaarAllocator.ValidateManual(draft.AmountPaise, outstanding, allocations);

        var numbers = outstanding.ToDictionary(invoice => invoice.InvoiceId, invoice => invoice.Number);
        return allocations
            .Where(row => row.AmountPaise != 0)
            .Select(row => new PaymentAllocation
            {
                InvoiceId = row.InvoiceId,
                InvoiceNumber = numbers[row.InvoiceId],
                AmountPaise = row.AmountPaise
            })
            .ToList();
    }

    private static List<OutstandingInvoice> Outstanding(SqliteConnection connection, SqliteTransaction? transaction, long customerId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, number, invoice_date, due_date, grand_total_paise, paid_paise + credited_paise
            FROM invoice
            WHERE customer_id = $customer AND status = 0 AND grand_total_paise > paid_paise + credited_paise
            ORDER BY invoice_date, id;
            """;
        command.Parameters.AddWithValue("$customer", customerId);

        var invoices = new List<OutstandingInvoice>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            invoices.Add(new OutstandingInvoice(
                reader.GetInt64(0),
                reader.GetString(1),
                DateOnly.ParseExact(reader.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                reader.IsDBNull(3) ? null : DateOnly.ParseExact(reader.GetString(3), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                reader.GetInt64(4),
                reader.GetInt64(5)));
        }

        return invoices;
    }

    private static void LoadAllocations(SqliteConnection connection, Payment payment)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.invoice_id, i.number, a.amount_paise
            FROM payment_allocation a
            JOIN invoice i ON i.id = a.invoice_id
            WHERE a.payment_id = $payment
            ORDER BY i.invoice_date, i.id;
            """;
        command.Parameters.AddWithValue("$payment", payment.Id);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            payment.Allocations.Add(new PaymentAllocation
            {
                PaymentId = payment.Id,
                InvoiceId = reader.GetInt64(0),
                InvoiceNumber = reader.GetString(1),
                AmountPaise = reader.GetInt64(2)
            });
        }
    }

    private static bool TokenExists(SqliteConnection connection, SqliteTransaction transaction, Guid token)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM payment WHERE client_token = $token;";
        command.Parameters.AddWithValue("$token", token.ToString("N"));
        return Convert.ToInt64(command.ExecuteScalar() ?? 0L) > 0;
    }

    private static int NextReceiptSerial(SqliteConnection connection, SqliteTransaction transaction, string financialYear)
    {
        using var bump = connection.CreateCommand();
        bump.Transaction = transaction;
        bump.CommandText = """
            INSERT INTO payment_sequence (financial_year, next_number) VALUES ($fy, 1)
            ON CONFLICT(financial_year) DO UPDATE SET next_number = next_number + 1;
            """;
        bump.Parameters.AddWithValue("$fy", financialYear);
        bump.ExecuteNonQuery();

        using var read = connection.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = "SELECT next_number FROM payment_sequence WHERE financial_year = $fy;";
        read.Parameters.AddWithValue("$fy", financialYear);
        return Convert.ToInt32(read.ExecuteScalar());
    }

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string MoneyLabel(long paise) => Amount.Format(paise);
}
