using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

/// <summary>
/// Owns the single local SQLite file that holds every shop record. Opened per operation,
/// with WAL and foreign keys on so a power cut cannot leave a half-written page behind.
/// </summary>
public sealed class AppDatabase
{
    private readonly string _path;

    public AppDatabase(string path)
    {
        _path = path;
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
    }

    public string FilePath => _path;

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    public int Migrate()
    {
        using var connection = Open();
        using (var create = connection.CreateCommand())
        {
            create.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version INTEGER PRIMARY KEY,
                    applied_at TEXT NOT NULL
                );
                """;
            create.ExecuteNonQuery();
        }

        var applied = new HashSet<int>();
        using (var read = connection.CreateCommand())
        {
            read.CommandText = "SELECT version FROM schema_migrations;";
            using var rows = read.ExecuteReader();
            while (rows.Read()) applied.Add(rows.GetInt32(0));
        }

        foreach (var (version, sql) in Migrations.All)
        {
            if (applied.Contains(version)) continue;

            using var transaction = connection.BeginTransaction(deferred: false);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql + "\nINSERT INTO schema_migrations (version, applied_at) VALUES ($version, $now);";
            command.Parameters.AddWithValue("$version", version);
            command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            command.ExecuteNonQuery();
            transaction.Commit();
        }

        return Migrations.All.Max(m => m.Version);
    }
}
