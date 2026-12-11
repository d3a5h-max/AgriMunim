using System.Globalization;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

public sealed class ProductRepository
{
    private readonly AppDatabase _database;

    public ProductRepository(AppDatabase database) => _database = database;

    public long Add(Product product)
    {
        var now = DateTime.UtcNow.ToString("O");
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO product (name, brand, category, unit, hsn_code, gst_rate, mrp_paise,
                                 purchase_price_paise, selling_price_paise, minimum_stock, requires_batch,
                                 is_active, created_at, updated_at)
            VALUES ($name, $brand, $category, $unit, $hsn, $rate, $mrp, $purchase, $selling, $min,
                    $batch, 1, $now, $now);
            SELECT last_insert_rowid();
            """;
        Bind(command, product);
        command.Parameters.AddWithValue("$now", now);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public void Update(Product product)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE product SET name = $name, brand = $brand, category = $category, unit = $unit,
                   hsn_code = $hsn, gst_rate = $rate, mrp_paise = $mrp, purchase_price_paise = $purchase,
                   selling_price_paise = $selling, minimum_stock = $min, requires_batch = $batch,
                   updated_at = $now
            WHERE id = $id;
            """;
        Bind(command, product);
        command.Parameters.AddWithValue("$id", product.Id);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public void SetActive(long productId, bool active)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE product SET is_active = $active, updated_at = $now WHERE id = $id;";
        command.Parameters.AddWithValue("$active", active ? 1 : 0);
        command.Parameters.AddWithValue("$id", productId);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<Product> List(string? search = null, bool includeInactive = false)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, brand, category, unit, hsn_code, gst_rate, mrp_paise, purchase_price_paise,
                   selling_price_paise, minimum_stock, requires_batch, is_active
            FROM product
            WHERE ($search = '' OR name LIKE $like OR brand LIKE $like OR category LIKE $like OR hsn_code LIKE $like)
              AND ($all = 1 OR is_active = 1)
            ORDER BY name COLLATE NOCASE;
            """;
        var term = (search ?? string.Empty).Trim();
        command.Parameters.AddWithValue("$search", term);
        command.Parameters.AddWithValue("$like", $"%{term}%");
        command.Parameters.AddWithValue("$all", includeInactive ? 1 : 0);

        var products = new List<Product>();
        using var rows = command.ExecuteReader();
        while (rows.Read()) products.Add(Read(rows));
        return products;
    }

    public Product? Get(long productId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, brand, category, unit, hsn_code, gst_rate, mrp_paise, purchase_price_paise,
                   selling_price_paise, minimum_stock, requires_batch, is_active
            FROM product WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", productId);
        using var rows = command.ExecuteReader();
        return rows.Read() ? Read(rows) : null;
    }

    public long AddBatch(ProductBatch batch, StockMovementType movement = StockMovementType.Opening)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO product_batch (product_id, batch_number, manufacture_date, expiry_date,
                                           quantity, cost_paise, state, received_at)
                VALUES ($product, $number, $mfg, $expiry, $qty, $cost, $state, $now);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$product", batch.ProductId);
            command.Parameters.AddWithValue("$number", batch.BatchNumber);
            command.Parameters.AddWithValue("$mfg", batch.ManufactureDate?.ToString("yyyy-MM-dd") ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("$expiry", batch.ExpiryDate?.ToString("yyyy-MM-dd") ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("$qty", Text(batch.Quantity));
            command.Parameters.AddWithValue("$cost", batch.CostPaise);
            command.Parameters.AddWithValue("$state", (int)batch.State);
            command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            var id = Convert.ToInt64(command.ExecuteScalar());

            Record(connection, transaction, batch.ProductId, id, movement, batch.Quantity, "Batch added");
            transaction.Commit();
            return id;
        }
    }

    public IReadOnlyList<ProductBatch> Batches(long productId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, product_id, batch_number, manufacture_date, expiry_date, quantity, cost_paise,
                   state, received_at
            FROM product_batch WHERE product_id = $product
            ORDER BY expiry_date IS NULL, expiry_date, batch_number;
            """;
        command.Parameters.AddWithValue("$product", productId);

        var batches = new List<ProductBatch>();
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            batches.Add(new ProductBatch
            {
                Id = rows.GetInt64(0),
                ProductId = rows.GetInt64(1),
                BatchNumber = rows.GetString(2),
                ManufactureDate = ParseDate(rows.IsDBNull(3) ? null : rows.GetString(3)),
                ExpiryDate = ParseDate(rows.IsDBNull(4) ? null : rows.GetString(4)),
                Quantity = ParseNumber(rows.GetString(5)),
                CostPaise = rows.GetInt64(6),
                State = (BatchState)rows.GetInt32(7),
                ReceivedAt = DateTime.Parse(rows.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            });
        }
        return batches;
    }

    /// <summary>
    /// Applies a signed quantity change to one batch and records the movement.
    /// A movement that would take stock below zero is refused unless the caller overrides it,
    /// which billing will do only with the owner's explicit permission.
    /// </summary>
    public decimal ApplyMovement(
        long productId,
        long? batchId,
        StockMovementType type,
        decimal quantityChange,
        string note,
        bool allowNegative = false)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);

        decimal remaining = 0;
        if (batchId is not null)
        {
            decimal current;
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT quantity FROM product_batch WHERE id = $id;";
                read.Parameters.AddWithValue("$id", batchId);
                var value = read.ExecuteScalar();
                if (value is null or DBNull)
                    throw new InvalidOperationException("The batch does not exist.");
                current = ParseNumber((string)value);
            }

            remaining = current + quantityChange;
            if (remaining < 0 && !allowNegative)
                throw new InvalidOperationException("Stock cannot go below zero.");

            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE product_batch SET quantity = $qty WHERE id = $id;";
            update.Parameters.AddWithValue("$qty", Text(remaining));
            update.Parameters.AddWithValue("$id", batchId);
            update.ExecuteNonQuery();
        }

        Record(connection, transaction, productId, batchId, type, quantityChange, note);
        transaction.Commit();
        return remaining;
    }

    /// <summary>
    /// Marks a batch as saleable, damaged or recalled. Non-saleable quantities stay on record
    /// but drop out of total stock.
    /// </summary>
    public void SetBatchState(long batchId, BatchState state)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE product_batch SET state = $state WHERE id = $id;";
        command.Parameters.AddWithValue("$state", (int)state);
        command.Parameters.AddWithValue("$id", batchId);
        if (command.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("The batch does not exist.");
    }

    public decimal TotalStock(long productId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT quantity FROM product_batch WHERE product_id = $id AND state = 0;";
        command.Parameters.AddWithValue("$id", productId);

        decimal total = 0;
        using var rows = command.ExecuteReader();
        while (rows.Read()) total += ParseNumber(rows.GetString(0));
        return total;
    }

    private void Record(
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

    private static void Bind(SqliteCommand command, Product product)
    {
        command.Parameters.AddWithValue("$name", product.Name);
        command.Parameters.AddWithValue("$brand", product.Brand);
        command.Parameters.AddWithValue("$category", product.Category);
        command.Parameters.AddWithValue("$unit", (int)product.Unit);
        command.Parameters.AddWithValue("$hsn", product.HsnCode);
        command.Parameters.AddWithValue("$rate", Text(product.GstRatePercent));
        command.Parameters.AddWithValue("$mrp", product.MrpPaise);
        command.Parameters.AddWithValue("$purchase", product.PurchasePricePaise);
        command.Parameters.AddWithValue("$selling", product.SellingPricePaise);
        command.Parameters.AddWithValue("$min", Text(product.MinimumStock));
        command.Parameters.AddWithValue("$batch", product.RequiresBatch ? 1 : 0);
    }

    private static Product Read(SqliteDataReader rows) => new()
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

    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static decimal ParseNumber(string value) =>
        decimal.Parse(value, CultureInfo.InvariantCulture);

    private static DateOnly? ParseDate(string? value) =>
        string.IsNullOrEmpty(value) ? null : DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
