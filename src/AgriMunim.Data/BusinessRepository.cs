using AgriMunim.Core.Domain;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

public sealed class BusinessRepository
{
    private readonly AppDatabase _database;

    public BusinessRepository(AppDatabase database) => _database = database;

    public bool HasProfile()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM business;";
        return Convert.ToInt32(command.ExecuteScalar()) > 0;
    }

    public BusinessProfile? Load()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT shop_name, owner_name, mobile_number, address_line, village, pin_code, state_code,
                   gst_registration, gstin, business_type, language, invoice_language, invoice_prefix,
                   paper_size, financial_year
            FROM business WHERE id = 1;
            """;

        using var rows = command.ExecuteReader();
        if (!rows.Read()) return null;

        return new BusinessProfile
        {
            ShopName = rows.GetString(0),
            OwnerName = rows.GetString(1),
            MobileNumber = rows.GetString(2),
            AddressLine1 = rows.GetString(3),
            City = rows.GetString(4),
            PinCode = rows.GetString(5),
            StateCode = rows.GetInt32(6),
            GstRegistrationType = (GstRegistrationType)rows.GetInt32(7),
            Gstin = rows.IsDBNull(8) ? null : rows.GetString(8),
            BusinessType = (BusinessType)rows.GetInt32(9),
            Language = AppLanguageCodes.FromCode(rows.GetString(10)),
            InvoiceLanguage = AppLanguageCodes.FromCode(rows.GetString(11)),
            InvoicePrefix = rows.GetString(12),
            PaperSize = rows.GetString(13),
            FinancialYear = rows.GetString(14)
        };
    }

    public void Save(BusinessProfile profile)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO business (id, shop_name, owner_name, mobile_number, address_line, village, pin_code,
                                  state_code, gst_registration, gstin, business_type, language, invoice_language,
                                  invoice_prefix, paper_size, financial_year, created_at, updated_at)
            VALUES (1, $shop, $owner, $mobile, $address, $city, $pin, $state, $gst, $gstin, $type, $language,
                    $invoiceLanguage, $prefix, $paper, $fy, $now, $now)
            ON CONFLICT(id) DO UPDATE SET
                shop_name = excluded.shop_name,
                owner_name = excluded.owner_name,
                mobile_number = excluded.mobile_number,
                address_line = excluded.address_line,
                village = excluded.village,
                pin_code = excluded.pin_code,
                state_code = excluded.state_code,
                gst_registration = excluded.gst_registration,
                gstin = excluded.gstin,
                business_type = excluded.business_type,
                language = excluded.language,
                invoice_language = excluded.invoice_language,
                invoice_prefix = excluded.invoice_prefix,
                paper_size = excluded.paper_size,
                financial_year = excluded.financial_year,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$shop", profile.ShopName);
        command.Parameters.AddWithValue("$owner", profile.OwnerName);
        command.Parameters.AddWithValue("$mobile", profile.MobileNumber);
        command.Parameters.AddWithValue("$address", profile.AddressLine1);
        command.Parameters.AddWithValue("$city", profile.City);
        command.Parameters.AddWithValue("$pin", profile.PinCode);
        command.Parameters.AddWithValue("$state", profile.StateCode);
        command.Parameters.AddWithValue("$gst", (int)profile.GstRegistrationType);
        command.Parameters.AddWithValue("$gstin", (object?)profile.Gstin ?? DBNull.Value);
        command.Parameters.AddWithValue("$type", (int)profile.BusinessType);
        command.Parameters.AddWithValue("$language", profile.Language.ToCode());
        command.Parameters.AddWithValue("$invoiceLanguage", profile.InvoiceLanguage.ToCode());
        command.Parameters.AddWithValue("$prefix", profile.InvoicePrefix);
        command.Parameters.AddWithValue("$paper", profile.PaperSize);
        command.Parameters.AddWithValue("$fy", profile.FinancialYear);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public string? GetPinHash()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT pin_hash FROM business WHERE id = 1;";
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : (string)value;
    }

    public void SetPinHash(string? hash)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE business SET pin_hash = $hash, updated_at = $now WHERE id = 1;";
        command.Parameters.AddWithValue("$hash", (object?)hash ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }
}
