using AgriMunim.Core.Domain;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

public sealed class CustomerRepository
{
    private readonly AppDatabase _database;

    public CustomerRepository(AppDatabase database) => _database = database;

    public long Add(Customer customer)
    {
        var now = DateTime.UtcNow.ToString("O");
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO customer (name, mobile, village, category, notes, is_active, created_at, updated_at)
            VALUES ($name, $mobile, $village, $category, $notes, 1, $now, $now);
            SELECT last_insert_rowid();
            """;
        Bind(command, customer);
        command.Parameters.AddWithValue("$now", now);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public void Update(Customer customer)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE customer SET name = $name, mobile = $mobile, village = $village, category = $category,
                   notes = $notes, updated_at = $now
            WHERE id = $id;
            """;
        Bind(command, customer);
        command.Parameters.AddWithValue("$id", customer.Id);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public Customer? Get(long customerId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, mobile, village, category, notes, is_active FROM customer WHERE id = $id;";
        command.Parameters.AddWithValue("$id", customerId);
        using var rows = command.ExecuteReader();
        return rows.Read() ? Read(rows) : null;
    }

    public IReadOnlyList<Customer> List(string? search = null)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, mobile, village, category, notes, is_active
            FROM customer
            WHERE is_active = 1
              AND ($search = '' OR name LIKE $like OR mobile LIKE $like OR village LIKE $like)
            ORDER BY name COLLATE NOCASE;
            """;
        var term = (search ?? string.Empty).Trim();
        command.Parameters.AddWithValue("$search", term);
        command.Parameters.AddWithValue("$like", $"%{term}%");

        var customers = new List<Customer>();
        using var rows = command.ExecuteReader();
        while (rows.Read()) customers.Add(Read(rows));
        return customers;
    }

    private static void Bind(SqliteCommand command, Customer customer)
    {
        command.Parameters.AddWithValue("$name", customer.Name);
        command.Parameters.AddWithValue("$mobile", customer.Mobile);
        command.Parameters.AddWithValue("$village", customer.Village);
        command.Parameters.AddWithValue("$category", customer.Category);
        command.Parameters.AddWithValue("$notes", customer.Notes);
    }

    private static Customer Read(SqliteDataReader rows) => new()
    {
        Id = rows.GetInt64(0),
        Name = rows.GetString(1),
        Mobile = rows.GetString(2),
        Village = rows.GetString(3),
        Category = rows.GetString(4),
        Notes = rows.GetString(5),
        IsActive = rows.GetInt32(6) == 1
    };
}
