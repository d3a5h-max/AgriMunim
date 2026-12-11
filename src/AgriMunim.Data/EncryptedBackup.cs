using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

public sealed record BackupInfo(DateTimeOffset CreatedAt, string ShopName, string AppVersion);

/// <summary>
/// Password-protected backup file: a consistent SQLite snapshot sealed with AES-GCM under a
/// PBKDF2-derived key. The metadata header stays readable so the owner can tell which file it is;
/// the business records inside are unreadable without the password.
/// </summary>
public static class EncryptedBackup
{
    private const string Magic = "AGRIBK1\n";
    private const int SaltBytes = 16;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int Iterations = 150_000;
    public const int MinPasswordLength = 8;

    public static byte[] Create(AppDatabase database, string password, string shopName, string appVersion = "1.0")
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
            throw new ArgumentException($"A backup password of at least {MinPasswordLength} characters is required.", nameof(password));

        var snapshot = Path.Combine(Path.GetTempPath(), $"agrimunim-snapshot-{Guid.NewGuid():N}.db");
        try
        {
            using (var connection = database.Open())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = $"VACUUM INTO '{snapshot.Replace("'", "''")}';";
                command.ExecuteNonQuery();
            }

            var plain = File.ReadAllBytes(snapshot);
            var metadata = JsonSerializer.SerializeToUtf8Bytes(new BackupInfo(
                DateTimeOffset.UtcNow,
                shopName,
                appVersion));

            var salt = RandomNumberGenerator.GetBytes(SaltBytes);
            var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
            var cipher = new byte[plain.Length];
            var tag = new byte[TagBytes];

            using (var aes = new AesGcm(key, TagBytes))
            {
                aes.Encrypt(nonce, plain, cipher, tag, metadata);
            }

            using var output = new MemoryStream();
            output.Write(Encoding.ASCII.GetBytes(Magic));
            output.Write(BitConverter.GetBytes(metadata.Length));
            output.Write(metadata);
            output.Write(salt);
            output.Write(nonce);
            output.Write(tag);
            output.Write(cipher);
            return output.ToArray();
        }
        finally
        {
            if (File.Exists(snapshot)) File.Delete(snapshot);
        }
    }

    public static BackupInfo ReadInfo(byte[] file)
    {
        var (metadata, _, _, _, _) = Split(file);
        return JsonSerializer.Deserialize<BackupInfo>(metadata)
            ?? throw new InvalidOperationException("This file is not an AgriMunim backup.");
    }

    /// <summary>
    /// Verifies the password and the snapshot, keeps the current database as a safety copy, then
    /// replaces it. Returns the path of the safety copy.
    /// </summary>
    public static string Restore(AppDatabase database, byte[] file, string password)
    {
        if (string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("The backup password is required.", nameof(password));

        CleanupStaleTemps();

        var (metadata, salt, nonce, tag, cipher) = Split(file);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        var plain = new byte[cipher.Length];

        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(nonce, cipher, tag, plain, metadata);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("The password does not open this backup.");
        }

        if (plain.Length < 100 || Encoding.ASCII.GetString(plain, 0, 16) != "SQLite format 3\0")
            throw new InvalidOperationException("The backup does not contain a valid database.");

        var temp = Path.Combine(Path.GetTempPath(), $"agrimunim-restore-{Guid.NewGuid():N}.db");
        try
        {
            File.WriteAllBytes(temp, plain);
            VerifySnapshot(temp);

            var target = database.FilePath;
            var safety = Path.Combine(
                Path.GetDirectoryName(target) ?? ".",
                $"{Path.GetFileNameWithoutExtension(target)}.before-restore-{DateTime.Now:yyyyMMdd-HHmmss}.db");

            SqliteConnection.ClearAllPools();
            if (File.Exists(target)) File.Copy(target, safety, overwrite: true);
            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                if (File.Exists(target + suffix)) File.Delete(target + suffix);
            }

            File.Copy(temp, target, overwrite: true);
            SqliteConnection.ClearAllPools();
            database.Migrate();
            return safety;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>Removes restore temp files a crashed earlier run left behind.</summary>
    private static void CleanupStaleTemps()
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), "agrimunim-restore-*.db"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void VerifySnapshot(string path)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly };
        using var connection = new SqliteConnection(builder.ToString());
        connection.Open();

        using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA integrity_check;";
            var result = Convert.ToString(check.ExecuteScalar());
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The backup is damaged and cannot be restored.");
        }

        using (var tables = connection.CreateCommand())
        {
            tables.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('business','invoice','invoice_line','product','customer','settings');";
            if (Convert.ToInt32(tables.ExecuteScalar()) < 6)
                throw new InvalidOperationException("The backup is missing business tables and cannot be restored.");
        }
    }

    private static (byte[] Metadata, byte[] Salt, byte[] Nonce, byte[] Tag, byte[] Cipher) Split(byte[] file)
    {
        var offset = Magic.Length + 4;
        if (file.Length < offset + SaltBytes + NonceBytes + TagBytes)
            throw new InvalidOperationException("This file is not an AgriMunim backup.");
        if (Encoding.ASCII.GetString(file, 0, Magic.Length) != Magic)
            throw new InvalidOperationException("This file is not an AgriMunim backup.");

        var length = BitConverter.ToInt32(file, Magic.Length);
        if (length <= 0 || length > 4096 || offset + length + SaltBytes + NonceBytes + TagBytes > file.Length)
            throw new InvalidOperationException("This backup file is damaged.");

        var metadata = file[offset..(offset + length)];
        offset += length;

        var salt = file[offset..(offset + SaltBytes)];
        offset += SaltBytes;
        var nonce = file[offset..(offset + NonceBytes)];
        offset += NonceBytes;
        var tag = file[offset..(offset + TagBytes)];
        offset += TagBytes;
        return (metadata, salt, nonce, tag, file[offset..]);
    }
}
