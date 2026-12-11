using System.Globalization;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Reports;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

/// <summary>
/// Reconciles physical cash from the real ledgers only: customer <c>payment</c> rows,
/// supplier <c>supplier_payment</c> rows and cash <c>expense</c> rows. No cash ledger is duplicated.
/// </summary>
public sealed class CashPositionRepository
{
    private static readonly int CashMode = (int)CollectionMode.Cash;

    private readonly AppDatabase _database;

    public CashPositionRepository(AppDatabase database) => _database = database;

    /// <summary>
    /// Opening, movements and closing cash for <paramref name="from"/>..<paramref name="to"/> inclusive.
    /// See <see cref="CashPosition"/> for the exact formula.
    /// </summary>
    public CashPosition Cash(DateOnly from, DateOnly to)
    {
        if (from > to)
        {
            throw new ArgumentOutOfRangeException(nameof(from), "The start date must not be after the end date.");
        }

        using var connection = _database.Open();
        var opening = Scalar(connection, """
            SELECT
                (SELECT COALESCE(SUM(amount_paise), 0) FROM payment
                  WHERE mode = $cash AND payment_date < $from)
              - (SELECT COALESCE(SUM(amount_paise), 0) FROM expense
                  WHERE payment_method = $cash AND is_personal_withdrawal = 0 AND expense_date < $from)
              - (SELECT COALESCE(SUM(amount_paise), 0) FROM expense
                  WHERE payment_method = $cash AND is_personal_withdrawal = 1 AND expense_date < $from)
              + (SELECT COALESCE(SUM(refund_paise), 0) FROM purchase_return
                 WHERE substr(return_date, 1, 10) < $from)
              - (SELECT COALESCE(SUM(refund_paise), 0) FROM sale_return
                 WHERE settlement = 2 AND substr(return_date, 1, 10) < $from)
              - (SELECT COALESCE(SUM(amount_paise), 0) FROM supplier_payment
                  WHERE mode = $cash AND payment_date < $from);
            """, command =>
        {
            command.Parameters.AddWithValue("$cash", CashMode);
            command.Parameters.AddWithValue("$from", Text(from));
        });

        var cashSales = Scalar(connection, """
            SELECT COALESCE(SUM(amount_paise), 0) FROM payment
            WHERE mode = $cash AND source = 1 AND payment_date >= $from AND payment_date <= $to;
            """, Range(command => BindRange(command, from, to)));

        var customerReceipts = Scalar(connection, """
            SELECT COALESCE(SUM(amount_paise), 0) FROM payment
            WHERE mode = $cash AND source = 0 AND payment_date >= $from AND payment_date <= $to;
            """, Range(command => BindRange(command, from, to)));

        var cashExpenses = Scalar(connection, """
            SELECT COALESCE(SUM(amount_paise), 0) FROM expense
            WHERE payment_method = $cash AND is_personal_withdrawal = 0
              AND expense_date >= $from AND expense_date <= $to;
            """, Range(command => BindRange(command, from, to)));

        var withdrawals = Scalar(connection, """
            SELECT COALESCE(SUM(amount_paise), 0) FROM expense
            WHERE payment_method = $cash AND is_personal_withdrawal = 1
              AND expense_date >= $from AND expense_date <= $to;
            """, Range(command => BindRange(command, from, to)));

        var cashPurchases = Scalar(connection, """
            SELECT COALESCE(SUM(amount_paise), 0) FROM supplier_payment
            WHERE mode = $cash AND source = 1 AND payment_date >= $from AND payment_date <= $to;
            """, Range(command => BindRange(command, from, to)));

        var supplierPayments = Scalar(connection, """
            SELECT COALESCE(SUM(amount_paise), 0) FROM supplier_payment
            WHERE mode = $cash AND source = 0 AND payment_date >= $from AND payment_date <= $to;
            """, Range(command => BindRange(command, from, to)));

        var salesRefunds = Scalar(connection, """
            SELECT COALESCE(SUM(refund_paise), 0) FROM sale_return
            WHERE settlement = 2 AND substr(return_date, 1, 10) >= $from AND substr(return_date, 1, 10) <= $to;
            """, command => BindRange(command, from, to));

        var supplierRefunds = Scalar(connection, """
            SELECT COALESCE(SUM(refund_paise), 0) FROM purchase_return
            WHERE substr(return_date, 1, 10) >= $from AND substr(return_date, 1, 10) <= $to;
            """, command => BindRange(command, from, to));

        var closing = opening + cashSales + customerReceipts + supplierRefunds
                      - cashExpenses - withdrawals - cashPurchases - supplierPayments - salesRefunds;

        return new CashPosition(
            from,
            to,
            opening,
            cashSales,
            customerReceipts,
            cashExpenses,
            withdrawals,
            cashPurchases,
            supplierPayments,
            salesRefunds,
            supplierRefunds,
            closing);
    }

    /// <summary>Today's cash movement, using the machine's local calendar date.</summary>
    public CashPosition TodayCash()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return Cash(today, today);
    }

    /// <summary>Closing cash up to and including <paramref name="date"/>, i.e. the cash-in-hand figure.</summary>
    public long ClosingCashOn(DateOnly date) => Cash(EarliestDate, date).ClosingCashPaise;

    private static readonly DateOnly EarliestDate = new(1900, 1, 1);

    private static Action<SqliteCommand> Range(Action<SqliteCommand> bind) => command =>
    {
        command.Parameters.AddWithValue("$cash", CashMode);
        bind(command);
    };

    private static void BindRange(SqliteCommand command, DateOnly from, DateOnly to)
    {
        command.Parameters.AddWithValue("$from", Text(from));
        command.Parameters.AddWithValue("$to", Text(to));
    }

    private static long Scalar(SqliteConnection connection, string sql, Action<SqliteCommand> bind)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        bind(command);
        return (long)command.ExecuteScalar()!;
    }

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
