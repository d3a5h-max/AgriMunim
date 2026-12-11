using AgriMunim.Core.Domain;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class EncryptedBackupTests : IDisposable
{
    private readonly string _sourcePath;
    private readonly AppDatabase _source;

    public EncryptedBackupTests()
    {
        _sourcePath = Path.Combine(Path.GetTempPath(), $"agrimunim-backup-src-{Guid.NewGuid():N}.db");
        _source = new AppDatabase(_sourcePath);
        _source.Migrate();
        var profile = new BusinessRepository(_source);
        profile.Save(new BusinessProfile { ShopName = "Shree Agro Agency", City = "Baramati", PinCode = "413102" });
        new ProductRepository(_source).Add(new Product
        {
            Name = "Urea 45kg", Category = "Fertiliser", Unit = MeasurementUnit.Bag,
            GstRatePercent = 5m, MrpPaise = 30_000, SellingPricePaise = 25_000
        });
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _sourcePath })
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                if (File.Exists(path + suffix)) File.Delete(path + suffix);
            }
        }
    }

    [Fact]
    public void Backup_restores_into_a_fresh_database()
    {
        var bytes = EncryptedBackup.Create(_source, "shop-1234", "Shree Agro Agency");
        var info = EncryptedBackup.ReadInfo(bytes);

        Assert.Equal("Shree Agro Agency", info.ShopName);
        Assert.DoesNotContain("urea", System.Text.Encoding.UTF8.GetString(bytes), StringComparison.OrdinalIgnoreCase);

        var targetPath = Path.Combine(Path.GetTempPath(), $"agrimunim-backup-dst-{Guid.NewGuid():N}.db");
        try
        {
            var target = new AppDatabase(targetPath);
            var safety = EncryptedBackup.Restore(target, bytes, "shop-1234");

            Assert.False(File.Exists(safety));
            Assert.Equal("Shree Agro Agency", new BusinessRepository(target).Load()!.ShopName);
            var product = new ProductRepository(target).List().Single();
            Assert.Equal("Urea 45kg", product.Name);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                if (File.Exists(targetPath + suffix)) File.Delete(targetPath + suffix);
            }
        }
    }

    [Fact]
    public void Wrong_password_is_refused_and_nothing_is_overwritten()
    {
        var bytes = EncryptedBackup.Create(_source, "right-password", "Shree Agro Agency");

        var exception = Assert.Throws<InvalidOperationException>(() =>
            EncryptedBackup.Restore(_source, bytes, "wrong-password"));
        Assert.Contains("password", exception.Message);

        Assert.Equal("Shree Agro Agency", new BusinessRepository(_source).Load()!.ShopName);
        Assert.Single(new ProductRepository(_source).List());
    }

    [Fact]
    public void Tampered_backup_is_rejected()
    {
        var bytes = EncryptedBackup.Create(_source, "shop-1234", "Shree Agro Agency");
        bytes[^10] ^= 0xFF;

        Assert.Throws<InvalidOperationException>(() => EncryptedBackup.Restore(_source, bytes, "shop-1234"));
    }

    [Fact]
    public void Restore_keeps_a_safety_copy_of_newer_data()
    {
        var bytes = EncryptedBackup.Create(_source, "shop-1234", "Shree Agro Agency");
        new ProductRepository(_source).Add(new Product
        {
            Name = "Newer DAP", Category = "Fertiliser", Unit = MeasurementUnit.Bag,
            GstRatePercent = 5m, MrpPaise = 40_000, SellingPricePaise = 35_000
        });

        var safety = EncryptedBackup.Restore(_source, bytes, "shop-1234");

        Assert.True(File.Exists(safety));
        Assert.Single(new ProductRepository(_source).List());
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            if (File.Exists(safety + suffix)) File.Delete(safety + suffix);
        }
        File.Delete(safety);
    }

    [Fact]
    public void Empty_password_is_refused()
    {
        Assert.Throws<ArgumentException>(() => EncryptedBackup.Create(_source, " ", "Shop"));
    }

    [Fact]
    public void Password_shorter_than_eight_characters_is_refused()
    {
        var error = Assert.Throws<ArgumentException>(() => EncryptedBackup.Create(_source, "shop123", "Shop"));

        Assert.Contains("8 characters", error.Message);
    }
}
