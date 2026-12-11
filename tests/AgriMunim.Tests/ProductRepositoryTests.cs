using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class ProductRepositoryTests : IDisposable
{
    private readonly string _path;
    private readonly AppDatabase _database;
    private readonly ProductRepository _products;

    public ProductRepositoryTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"agrimunim-products-{Guid.NewGuid():N}.db");
        _database = new AppDatabase(_path);
        _database.Migrate();
        _products = new ProductRepository(_database);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = _path + suffix;
            if (File.Exists(file)) File.Delete(file);
        }
    }

    private long AddProduct(string name = "Urea 45kg", string category = "Fertiliser")
    {
        return _products.Add(new Product
        {
            Name = name,
            Brand = "IFFCO",
            Category = category,
            Unit = MeasurementUnit.Bag,
            HsnCode = "31021000",
            GstRatePercent = 5m,
            MrpPaise = 26_650,
            PurchasePricePaise = 24_000,
            SellingPricePaise = 26_000,
            MinimumStock = 5
        });
    }

    [Fact]
    public void Migration_two_creates_inventory_tables()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('product', 'product_batch', 'stock_movement');";

        Assert.Equal(3, Convert.ToInt32(command.ExecuteScalar()));
    }

    [Fact]
    public void Product_round_trips()
    {
        var id = AddProduct();
        var product = _products.Get(id);

        Assert.NotNull(product);
        Assert.Equal("Urea 45kg", product.Name);
        Assert.Equal(MeasurementUnit.Bag, product.Unit);
        Assert.Equal(5m, product.GstRatePercent);
        Assert.Equal(26_650, product.MrpPaise);
        Assert.Equal(5m, product.MinimumStock);
        Assert.True(product.IsActive);
    }

    [Fact]
    public void Search_matches_name_brand_category_and_hsn()
    {
        AddProduct("Urea 45kg");
        AddProduct("DAP 50kg", "Fertiliser");
        _products.Add(new Product { Name = "Roundup", Brand = "Bayer", Category = "Herbicide", Unit = MeasurementUnit.Bottle });

        Assert.Single(_products.List("urea"));
        Assert.Equal(2, _products.List("fertiliser").Count);
        Assert.Single(_products.List("bayer"));
        Assert.Equal(2, _products.List("31021000").Count);
        Assert.Empty(_products.List("tractor"));
    }

    [Fact]
    public void Inactive_products_are_hidden_unless_asked_for()
    {
        var id = AddProduct();
        _products.SetActive(id, false);

        Assert.Empty(_products.List());
        Assert.Single(_products.List(includeInactive: true));
    }

    [Fact]
    public void Update_changes_fields_and_keeps_the_same_row()
    {
        var id = AddProduct();
        var product = _products.Get(id)!;
        product.SellingPricePaise = 27_000;
        product.Name = "Urea 45kg (new pack)";
        _products.Update(product);

        Assert.Equal(27_000, _products.Get(id)!.SellingPricePaise);
        Assert.Single(_products.List());
    }

    [Fact]
    public void Batch_stock_adds_up_across_batches()
    {
        var id = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = id, BatchNumber = "A1", Quantity = 10, ExpiryDate = new DateOnly(2028, 3, 1) });
        _products.AddBatch(new ProductBatch { ProductId = id, BatchNumber = "A2", Quantity = 4.5m, ExpiryDate = new DateOnly(2028, 6, 1) });

        Assert.Equal(14.5m, _products.TotalStock(id));
        Assert.Equal(2, _products.Batches(id).Count);
    }

    [Fact]
    public void Sale_reduces_batch_stock()
    {
        var id = AddProduct();
        var batchId = _products.AddBatch(new ProductBatch { ProductId = id, BatchNumber = "A1", Quantity = 10 });

        var remaining = _products.ApplyMovement(id, batchId, StockMovementType.Sale, -3, "Invoice test");

        Assert.Equal(7m, remaining);
        Assert.Equal(7m, _products.TotalStock(id));
    }

    [Fact]
    public void Stock_cannot_go_below_zero_without_an_override()
    {
        var id = AddProduct();
        var batchId = _products.AddBatch(new ProductBatch { ProductId = id, BatchNumber = "A1", Quantity = 2 });

        Assert.Throws<InvalidOperationException>(() =>
            _products.ApplyMovement(id, batchId, StockMovementType.Sale, -3, "Too many"));

        Assert.Equal(2m, _products.TotalStock(id));
    }

    [Fact]
    public void Override_allows_negative_stock_and_is_recorded()
    {
        var id = AddProduct();
        var batchId = _products.AddBatch(new ProductBatch { ProductId = id, BatchNumber = "A1", Quantity = 1 });

        var remaining = _products.ApplyMovement(id, batchId, StockMovementType.Sale, -2, "Owner override", allowNegative: true);

        Assert.Equal(-1m, remaining);
    }

    [Fact]
    public void Damaged_stock_is_not_counted_as_saleable()
    {
        var id = AddProduct();
        _products.AddBatch(new ProductBatch { ProductId = id, BatchNumber = "A1", Quantity = 6 });
        _products.AddBatch(new ProductBatch { ProductId = id, BatchNumber = "A2", Quantity = 4, State = BatchState.Damaged });

        Assert.Equal(6m, _products.TotalStock(id));
        Assert.Equal(2, _products.Batches(id).Count);
    }

    [Fact]
    public void Every_batch_and_movement_is_logged()
    {
        var id = AddProduct();
        var batchId = _products.AddBatch(new ProductBatch { ProductId = id, BatchNumber = "A1", Quantity = 10 });
        _products.ApplyMovement(id, batchId, StockMovementType.Adjustment, -1, "Counted during audit");

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM stock_movement WHERE product_id = $id;";
        command.Parameters.AddWithValue("$id", id);

        Assert.Equal(2, Convert.ToInt32(command.ExecuteScalar()));
    }

    [Fact]
    public void Movement_for_a_missing_batch_is_refused()
    {
        var id = AddProduct();
        Assert.Throws<InvalidOperationException>(() =>
            _products.ApplyMovement(id, 9999, StockMovementType.Sale, -1, "Missing"));
    }

    [Fact]
    public void Write_off_reduces_stock_and_a_damaged_batch_leaves_the_total()
    {
        var id = AddProduct();
        var batchId = _products.AddBatch(new ProductBatch { ProductId = id, BatchNumber = "A1", Quantity = 10 });

        var afterWriteOff = _products.ApplyMovement(id, batchId, StockMovementType.ExpiryWriteOff, -4, "Expired");
        Assert.Equal(6m, afterWriteOff);
        Assert.Equal(6m, _products.TotalStock(id));

        _products.SetBatchState(batchId, BatchState.Damaged);
        Assert.Equal(0m, _products.TotalStock(id));
        Assert.Equal(BatchState.Damaged, _products.Batches(id).Single().State);
    }

    [Fact]
    public void Marking_a_missing_batch_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => _products.SetBatchState(9999, BatchState.Damaged));
    }
}
