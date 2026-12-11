using System.Globalization;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

public sealed record SupplierRow(
    long SupplierId,
    string Name,
    string Mobile,
    long TotalPurchasesPaise,
    long OutstandingPaise,
    DateOnly? LastPaymentDate);

/// <summary>Suppliers, their purchase totals and what the shop still owes them (Spec §7.1, UI §13.1).</summary>
public sealed class SupplierRepository
{
    private readonly AppDatabase _database;

    public SupplierRepository(AppDatabase database) => _database = database;

    public long Add(Supplier supplier)
    {
        Check(supplier);
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO supplier (name, contact_person, mobile, gstin, address_line, city, state_code, notes,
                                  is_active, created_at, updated_at)
            VALUES ($name, $contact, $mobile, $gstin, $address, $city, $state, $notes, $active, $now, $now);
            SELECT last_insert_rowid();
            """;
        Bind(command, supplier);
        command.Parameters.AddWithValue("$active", supplier.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public void Update(Supplier supplier)
    {
        if (supplier.Id <= 0) throw new InvalidOperationException("The supplier does not exist.");
        Check(supplier);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE supplier
            SET name = $name, contact_person = $contact, mobile = $mobile, gstin = $gstin,
                address_line = $address, city = $city, state_code = $state, notes = $notes,
                is_active = $active, updated_at = $now
            WHERE id = $id;
            """;
        Bind(command, supplier);
        command.Parameters.AddWithValue("$active", supplier.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$id", supplier.Id);
        command.ExecuteNonQuery();
    }

    public void SetActive(long supplierId, bool active)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE supplier SET is_active = $active, updated_at = $now WHERE id = $id;";
        command.Parameters.AddWithValue("$active", active ? 1 : 0);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$id", supplierId);
        command.ExecuteNonQuery();
    }

    public Supplier? Get(long supplierId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, contact_person, mobile, gstin, address_line, city, state_code, notes, is_active
            FROM supplier WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", supplierId);

        using var rows = command.ExecuteReader();
        if (!rows.Read()) return null;
        return new Supplier
        {
            Id = rows.GetInt64(0),
            Name = rows.GetString(1),
            ContactPerson = rows.GetString(2),
            Mobile = rows.GetString(3),
            Gstin = rows.GetString(4),
            AddressLine = rows.GetString(5),
            City = rows.GetString(6),
            StateCode = rows.GetInt32(7),
            Notes = rows.GetString(8),
            IsActive = rows.GetInt32(9) == 1
        };
    }

    public IReadOnlyList<Supplier> List(string? search = null, bool includeInactive = false)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, contact_person, mobile, gstin, address_line, city, state_code, notes, is_active
            FROM supplier
            WHERE ($all = 1 OR is_active = 1)
              AND ($search = '' OR name LIKE $like OR mobile LIKE $like
                   OR contact_person LIKE $like OR gstin LIKE $like)
            ORDER BY name;
            """;
        var term = (search ?? string.Empty).Trim();
        command.Parameters.AddWithValue("$all", includeInactive ? 1 : 0);
        command.Parameters.AddWithValue("$search", term);
        command.Parameters.AddWithValue("$like", $"%{term}%");

        var suppliers = new List<Supplier>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            suppliers.Add(new Supplier
            {
                Id = rows.GetInt64(0),
                Name = rows.GetString(1),
                ContactPerson = rows.GetString(2),
                Mobile = rows.GetString(3),
                Gstin = rows.GetString(4),
                AddressLine = rows.GetString(5),
                City = rows.GetString(6),
                StateCode = rows.GetInt32(7),
                Notes = rows.GetString(8),
                IsActive = rows.GetInt32(9) == 1
            });
        }

        return suppliers;
    }

    /// <summary>The supplier list with purchase totals, outstanding balance and last payment date.</summary>
    public IReadOnlyList<SupplierRow> Overview(string? search = null)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.id, s.name, s.mobile,
                   COALESCE(SUM(CASE WHEN p.status = 0 THEN p.grand_total_paise ELSE 0 END), 0) AS purchases,
                   COALESCE(SUM(CASE WHEN p.status = 0 THEN p.grand_total_paise - p.paid_paise - p.credited_paise ELSE 0 END), 0) AS outstanding,
                   (SELECT MAX(sp.payment_date) FROM supplier_payment sp WHERE sp.supplier_id = s.id)
            FROM supplier s
            LEFT JOIN purchase p ON p.supplier_id = s.id
            WHERE s.is_active = 1
              AND ($search = '' OR s.name LIKE $like OR s.mobile LIKE $like)
            GROUP BY s.id
            ORDER BY outstanding DESC, s.name;
            """;
        var term = (search ?? string.Empty).Trim();
        command.Parameters.AddWithValue("$search", term);
        command.Parameters.AddWithValue("$like", $"%{term}%");

        var rowsOut = new List<SupplierRow>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            rowsOut.Add(new SupplierRow(
                rows.GetInt64(0),
                rows.GetString(1),
                rows.GetString(2),
                rows.GetInt64(3),
                rows.GetInt64(4),
                rows.IsDBNull(5) ? null : DateOnly.ParseExact(rows.GetString(5), "yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        return rowsOut;
    }

    public long TotalOutstanding(long supplierId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(SUM(grand_total_paise - paid_paise - credited_paise), 0)
            FROM purchase
            WHERE supplier_id = $supplier AND status = 0 AND grand_total_paise > paid_paise + credited_paise;
            """;
        command.Parameters.AddWithValue("$supplier", supplierId);
        return Convert.ToInt64(command.ExecuteScalar() ?? 0L);
    }

    public IReadOnlyList<StatementRow> Statement(long supplierId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT invoice_date, 'Purchase ' || number, grand_total_paise, invoice_date || ':' || id
            FROM purchase
            WHERE supplier_id = $supplier AND status = 0
            UNION ALL
            SELECT return_date, 'Return ' || number, -total_paise, return_date || ':' || id
            FROM purchase_return
            WHERE supplier_id = $supplier
            UNION ALL
            SELECT payment_date, 'Payment ' || receipt_number, -amount_paise, payment_date || ':' || id
            FROM supplier_payment
            WHERE supplier_id = $supplier
            ORDER BY 4;
            """;
        command.Parameters.AddWithValue("$supplier", supplierId);

        var statement = new List<StatementRow>();
        var balance = 0L;
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            var date = DateOnly.ParseExact(rows.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var description = rows.GetString(1);
            var amount = rows.GetInt64(2);
            balance += amount;
            statement.Add(amount >= 0
                ? new StatementRow(date, description, amount, 0, balance)
                : new StatementRow(date, description, 0, -amount, balance));
        }

        return statement;
    }

    public string MoneyLabel(long paise) => Amount.Format(paise);

    private static void Check(Supplier supplier)
    {
        supplier.Name = supplier.Name.Trim();
        if (supplier.Name.Length == 0)
            throw new InvalidOperationException("The supplier needs a name.");

        if (supplier.StateCode is < 1 or > 99)
            throw new InvalidOperationException("Choose the supplier's state.");

        supplier.Gstin = supplier.Gstin.Trim().ToUpperInvariant();
        if (supplier.Gstin.Length > 0 && supplier.Gstin.Length != 15)
            throw new InvalidOperationException("A GSTIN is 15 characters, or leave it blank for an unregistered supplier.");
    }

    private static void Bind(SqliteCommand command, Supplier supplier)
    {
        command.Parameters.AddWithValue("$name", supplier.Name);
        command.Parameters.AddWithValue("$contact", supplier.ContactPerson.Trim());
        command.Parameters.AddWithValue("$mobile", supplier.Mobile.Trim());
        command.Parameters.AddWithValue("$gstin", supplier.Gstin.Trim().ToUpperInvariant());
        command.Parameters.AddWithValue("$address", supplier.AddressLine.Trim());
        command.Parameters.AddWithValue("$city", supplier.City.Trim());
        command.Parameters.AddWithValue("$state", supplier.StateCode);
        command.Parameters.AddWithValue("$notes", supplier.Notes.Trim());
    }
}
