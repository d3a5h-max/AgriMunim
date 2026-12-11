using System.Globalization;
using System.Text.Json;

namespace AgriMunim.Data;

public sealed record HeldBillLine(long ProductId, decimal Quantity, long RatePaise, long DiscountPaise);

/// <summary>A parked bill. It never touches invoice, payment or stock tables, so holding is not a sale.</summary>
public sealed record HeldBill(
    long Id,
    DateTime CreatedAt,
    long? CustomerId,
    string CustomerName,
    int LineCount,
    long ApproxTotalPaise,
    IReadOnlyList<HeldBillLine> Lines);

public sealed class HeldBillRepository
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly AppDatabase _database;

    public HeldBillRepository(AppDatabase database) => _database = database;

    public long Save(long? customerId, string customerName, IReadOnlyList<HeldBillLine> lines, long approxTotalPaise)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0) throw new ArgumentException("A held bill needs at least one line.", nameof(lines));

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO held_bill (created_at, customer_id, customer_name, line_count, approx_total_paise, payload)
            VALUES ($now, $customer, $name, $count, $total, $payload);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$customer", (object?)customerId ?? DBNull.Value);
        command.Parameters.AddWithValue("$name", customerName ?? string.Empty);
        command.Parameters.AddWithValue("$count", lines.Count);
        command.Parameters.AddWithValue("$total", approxTotalPaise);
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(lines, Json));
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public IReadOnlyList<HeldBill> List()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, created_at, customer_id, customer_name, line_count, approx_total_paise, payload
            FROM held_bill ORDER BY created_at DESC, id DESC;
            """;
        using var rows = command.ExecuteReader();
        var bills = new List<HeldBill>();
        while (rows.Read()) bills.Add(Read(rows));
        return bills;
    }

    public HeldBill? Get(long id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, created_at, customer_id, customer_name, line_count, approx_total_paise, payload
            FROM held_bill WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        using var rows = command.ExecuteReader();
        return rows.Read() ? Read(rows) : null;
    }

    public bool Remove(long id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM held_bill WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    private static HeldBill Read(Microsoft.Data.Sqlite.SqliteDataReader rows) => new(
        rows.GetInt64(0),
        DateTime.Parse(rows.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        rows.IsDBNull(2) ? null : rows.GetInt64(2),
        rows.GetString(3),
        rows.GetInt32(4),
        rows.GetInt64(5),
        JsonSerializer.Deserialize<List<HeldBillLine>>(rows.GetString(6), Json) ?? new List<HeldBillLine>());
}
