using AgriMunim.Core.Domain;
using AgriMunim.Core.Security;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly string _path;
    private readonly AppDatabase _database;

    public DatabaseTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"agrimunim-test-{Guid.NewGuid():N}.db");
        _database = new AppDatabase(_path);
        _database.Migrate();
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

    [Fact]
    public void Fresh_database_has_no_profile()
    {
        Assert.False(new BusinessRepository(_database).HasProfile());
    }

    [Fact]
    public void Migration_is_idempotent()
    {
        var latest = Migrations.All.Max(m => m.Version);
        Assert.Equal(latest, _database.Migrate());
        Assert.Equal(latest, _database.Migrate());
    }

    [Fact]
    public void Profile_round_trips_through_sqlite()
    {
        var repository = new BusinessRepository(_database);
        repository.Save(new BusinessProfile
        {
            ShopName = "Shree Agro Agency",
            OwnerName = "Krishna Patil",
            MobileNumber = "9876543210",
            AddressLine1 = "Main Road",
            City = "Baramati",
            PinCode = "413102",
            StateCode = 27,
            GstRegistrationType = GstRegistrationType.Regular,
            Gstin = "27AAPFU0939F1ZV",
            BusinessType = BusinessType.RetailerAndWholesaler,
            Language = AppLanguage.Marathi,
            InvoiceLanguage = AppLanguage.Marathi,
            InvoicePrefix = "SAA",
            PaperSize = "A5",
            FinancialYear = "2026-27"
        });

        var loaded = repository.Load();

        Assert.NotNull(loaded);
        Assert.True(repository.HasProfile());
        Assert.Equal("Shree Agro Agency", loaded.ShopName);
        Assert.Equal("Baramati", loaded.City);
        Assert.Equal(27, loaded.StateCode);
        Assert.Equal(GstRegistrationType.Regular, loaded.GstRegistrationType);
        Assert.Equal("27AAPFU0939F1ZV", loaded.Gstin);
        Assert.Equal(AppLanguage.Marathi, loaded.Language);
        Assert.Equal("SAA", loaded.InvoicePrefix);
        Assert.Equal("2026-27", loaded.FinancialYear);
    }

    [Fact]
    public void Saving_twice_updates_the_single_row()
    {
        var repository = new BusinessRepository(_database);
        repository.Save(new BusinessProfile { ShopName = "First", OwnerName = "A", MobileNumber = "9000000000" });
        repository.Save(new BusinessProfile { ShopName = "Second", OwnerName = "B", MobileNumber = "9000000001" });

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM business;";

        Assert.Equal(1, Convert.ToInt32(command.ExecuteScalar()));
        Assert.Equal("Second", repository.Load()!.ShopName);
    }

    [Fact]
    public void Unregistered_shop_stores_no_gstin()
    {
        var repository = new BusinessRepository(_database);
        repository.Save(new BusinessProfile { ShopName = "S", OwnerName = "O", MobileNumber = "9000000000" });

        Assert.Null(repository.Load()!.Gstin);
    }

    [Fact]
    public void Owner_pin_hash_survives_a_profile_edit()
    {
        var repository = new BusinessRepository(_database);
        repository.Save(new BusinessProfile { ShopName = "S", OwnerName = "O", MobileNumber = "9000000000" });
        repository.SetPinHash(PinHasher.Hash("4321"));

        repository.Save(new BusinessProfile { ShopName = "S renamed", OwnerName = "O", MobileNumber = "9000000000" });

        Assert.True(PinHasher.Verify("4321", repository.GetPinHash()));
    }

    [Fact]
    public void Settings_are_stored_and_overwritten()
    {
        var settings = new SettingsRepository(_database);
        Assert.Null(settings.Get("backup_folder"));

        settings.Set("backup_folder", @"D:\backups");
        settings.Set("backup_folder", @"E:\backups");

        Assert.Equal(@"E:\backups", settings.Get("backup_folder"));
    }
}
