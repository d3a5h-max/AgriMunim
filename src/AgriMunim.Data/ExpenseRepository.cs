using System.Globalization;
using AgriMunim.Core.Domain;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data;

/// <summary>
/// Reads and writes the expense register. Expenses are only ever moved by an explicit owner action;
/// personal withdrawals share the table but carry <see cref="Expense.IsPersonalWithdrawal"/> and are
/// excluded from every business-expense total.
/// </summary>
public sealed class ExpenseRepository
{
    private static readonly DateOnly EarliestExpenseDate = new(2000, 1, 1);

    private readonly AppDatabase _database;

    public ExpenseRepository(AppDatabase database) => _database = database;

    public IReadOnlyList<ExpenseCategory> Categories()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, is_system, is_personal_withdrawal, created_at
            FROM expense_category
            ORDER BY is_system DESC, name COLLATE NOCASE;
            """;

        var rows = new List<ExpenseCategory>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new ExpenseCategory
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                IsSystem = reader.GetInt32(2) == 1,
                IsPersonalWithdrawal = reader.GetInt32(3) == 1,
                CreatedAt = ParseTimestamp(reader.GetString(4))
            });
        }

        return rows;
    }

    public long AddCategory(string name, bool isPersonalWithdrawal = false)
    {
        var clean = CleanName(name);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO expense_category (name, is_system, is_personal_withdrawal, created_at)
            VALUES ($name, 0, $personal, $created)
            RETURNING id;
            """;
        command.Parameters.AddWithValue("$name", clean);
        command.Parameters.AddWithValue("$personal", isPersonalWithdrawal ? 1 : 0);
        command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return (long)command.ExecuteScalar()!;
    }

    public Expense Add(ExpenseDraft draft)
    {
        var category = RequireCategory(draft.CategoryId);
        Validate(draft, category);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO expense
                (expense_date, category_id, amount_paise, payment_method, description, is_personal_withdrawal, created_at)
            VALUES ($date, $category, $amount, $method, $description, $personal, $created)
            RETURNING id;
            """;
        command.Parameters.AddWithValue("$date", Text(draft.Date));
        command.Parameters.AddWithValue("$category", draft.CategoryId);
        command.Parameters.AddWithValue("$amount", draft.AmountPaise);
        command.Parameters.AddWithValue("$method", (int)draft.PaymentMethod);
        command.Parameters.AddWithValue("$description", DbValue(CleanDescription(draft.Description)));
        command.Parameters.AddWithValue("$personal", category.IsPersonalWithdrawal ? 1 : 0);
        command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));

        var id = (long)command.ExecuteScalar()!;
        return Get(id) ?? throw new InvalidOperationException("The expense could not be read back.");
    }

    /// <summary>
    /// The Windows owner may correct an expense. The mobile restrictions that mention "editing expenses"
    /// do not apply on the owner's PC. All add-time validation runs again.
    /// </summary>
    public void Update(long id, ExpenseDraft draft)
    {
        _ = Get(id) ?? throw new InvalidOperationException("That expense no longer exists.");
        var category = RequireCategory(draft.CategoryId);
        Validate(draft, category);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE expense
            SET expense_date = $date,
                category_id = $category,
                amount_paise = $amount,
                payment_method = $method,
                description = $description,
                is_personal_withdrawal = $personal
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$date", Text(draft.Date));
        command.Parameters.AddWithValue("$category", draft.CategoryId);
        command.Parameters.AddWithValue("$amount", draft.AmountPaise);
        command.Parameters.AddWithValue("$method", (int)draft.PaymentMethod);
        command.Parameters.AddWithValue("$description", DbValue(CleanDescription(draft.Description)));
        command.Parameters.AddWithValue("$personal", category.IsPersonalWithdrawal ? 1 : 0);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public Expense? Get(long id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT e.id, e.expense_date, e.category_id, c.name, e.amount_paise, e.payment_method,
                   e.description, e.is_personal_withdrawal, e.created_at
            FROM expense e
            JOIN expense_category c ON c.id = e.category_id
            WHERE e.id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<Expense> List(ExpenseFilter filter)
    {
        var where = new List<string>();
        using var connection = _database.Open();
        using var command = connection.CreateCommand();

        if (filter.From.HasValue)
        {
            where.Add("e.expense_date >= $from");
            command.Parameters.AddWithValue("$from", Text(filter.From.Value));
        }

        if (filter.To.HasValue)
        {
            where.Add("e.expense_date <= $to");
            command.Parameters.AddWithValue("$to", Text(filter.To.Value));
        }

        if (filter.CategoryId.HasValue)
        {
            where.Add("e.category_id = $category");
            command.Parameters.AddWithValue("$category", filter.CategoryId.Value);
        }

        if (filter.PaymentMethod.HasValue)
        {
            where.Add("e.payment_method = $method");
            command.Parameters.AddWithValue("$method", (int)filter.PaymentMethod.Value);
        }

        if (!filter.IncludePersonalWithdrawals)
        {
            where.Add("e.is_personal_withdrawal = 0");
        }

        command.CommandText = $"""
            SELECT e.id, e.expense_date, e.category_id, c.name, e.amount_paise, e.payment_method,
                   e.description, e.is_personal_withdrawal, e.created_at
            FROM expense e
            JOIN expense_category c ON c.id = e.category_id
            {(where.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", where))}
            ORDER BY e.expense_date DESC, e.id DESC;
            """;

        var rows = new List<Expense>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    public ExpenseTotals Totals(DateOnly from, DateOnly to)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(SUM(CASE WHEN is_personal_withdrawal = 0 THEN amount_paise ELSE 0 END), 0),
                   COALESCE(SUM(CASE WHEN is_personal_withdrawal = 1 THEN amount_paise ELSE 0 END), 0),
                   COUNT(*)
            FROM expense
            WHERE expense_date >= $from AND expense_date <= $to;
            """;
        command.Parameters.AddWithValue("$from", Text(from));
        command.Parameters.AddWithValue("$to", Text(to));

        using var reader = command.ExecuteReader();
        reader.Read();
        return new ExpenseTotals(from, to, reader.GetInt64(0), reader.GetInt64(1), reader.GetInt32(2));
    }

    /// <summary>Business expenses for one calendar day; personal withdrawals are not included.</summary>
    public long TodayTotal(DateOnly date) => BusinessTotal(date, date);

    /// <summary>Business expenses for a whole calendar month; personal withdrawals are not included.</summary>
    public long MonthTotal(int year, int month)
    {
        var from = new DateOnly(year, month, 1);
        return BusinessTotal(from, from.AddMonths(1).AddDays(-1));
    }

    public IReadOnlyList<ExpenseCategoryTotal> TotalsByCategory(DateOnly from, DateOnly to, bool includePersonal = false)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT c.id, c.name, c.is_personal_withdrawal, SUM(e.amount_paise)
            FROM expense e
            JOIN expense_category c ON c.id = e.category_id
            WHERE e.expense_date >= $from AND e.expense_date <= $to
              {(includePersonal ? string.Empty : "AND e.is_personal_withdrawal = 0")}
            GROUP BY c.id, c.name, c.is_personal_withdrawal
            ORDER BY SUM(e.amount_paise) DESC, c.name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$from", Text(from));
        command.Parameters.AddWithValue("$to", Text(to));

        var rows = new List<ExpenseCategoryTotal>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new ExpenseCategoryTotal(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt32(2) == 1,
                reader.GetInt64(3)));
        }

        return rows;
    }

    public IReadOnlyList<ExpenseMethodTotal> TotalsByMethod(DateOnly from, DateOnly to, bool includePersonal = false)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT payment_method, SUM(amount_paise)
            FROM expense
            WHERE expense_date >= $from AND expense_date <= $to
              {(includePersonal ? string.Empty : "AND is_personal_withdrawal = 0")}
            GROUP BY payment_method
            ORDER BY SUM(amount_paise) DESC;
            """;
        command.Parameters.AddWithValue("$from", Text(from));
        command.Parameters.AddWithValue("$to", Text(to));

        var rows = new List<ExpenseMethodTotal>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new ExpenseMethodTotal((CollectionMode)reader.GetInt32(0), reader.GetInt64(1)));
        }

        return rows;
    }

    private long BusinessTotal(DateOnly from, DateOnly to)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(SUM(amount_paise), 0)
            FROM expense
            WHERE expense_date >= $from AND expense_date <= $to
              AND is_personal_withdrawal = 0;
            """;
        command.Parameters.AddWithValue("$from", Text(from));
        command.Parameters.AddWithValue("$to", Text(to));
        return (long)command.ExecuteScalar()!;
    }

    private ExpenseCategory RequireCategory(long categoryId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, is_system, is_personal_withdrawal, created_at
            FROM expense_category WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", categoryId);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            throw new InvalidOperationException("Choose an expense category that exists.");
        }

        return new ExpenseCategory
        {
            Id = reader.GetInt64(0),
            Name = reader.GetString(1),
            IsSystem = reader.GetInt32(2) == 1,
            IsPersonalWithdrawal = reader.GetInt32(3) == 1,
            CreatedAt = ParseTimestamp(reader.GetString(4))
        };
    }

    private static void Validate(ExpenseDraft draft, ExpenseCategory category)
    {
        if (draft.AmountPaise <= 0)
        {
            throw new InvalidOperationException("Expense amount must be more than zero.");
        }

        if (!Enum.IsDefined(draft.PaymentMethod))
        {
            throw new InvalidOperationException("Choose a valid payment method.");
        }

        if (draft.Date > DateOnly.FromDateTime(DateTime.Today))
        {
            throw new InvalidOperationException("An expense cannot be dated in the future.");
        }

        if (draft.Date < EarliestExpenseDate)
        {
            throw new InvalidOperationException("That expense date is not valid.");
        }

        if (category.IsPersonalWithdrawal && draft.PaymentMethod != CollectionMode.Cash)
        {
            throw new InvalidOperationException("A personal withdrawal must be paid by cash.");
        }
    }

    private static string CleanName(string? name)
    {
        var clean = (name ?? string.Empty).Trim();
        if (clean.Length == 0)
        {
            throw new InvalidOperationException("Give the category a name.");
        }

        if (clean.Length > 60)
        {
            throw new InvalidOperationException("Category names must be 60 characters or fewer.");
        }

        return clean;
    }

    private static string? CleanDescription(string? description)
    {
        var clean = (description ?? string.Empty).Trim();
        if (clean.Length > 500)
        {
            throw new InvalidOperationException("The description must be 500 characters or fewer.");
        }

        return clean.Length == 0 ? null : clean;
    }

    private static object DbValue(string? value) => value is null ? DBNull.Value : value;

    private static Expense Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        Date = DateOnly.ParseExact(reader.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture),
        CategoryId = reader.GetInt64(2),
        CategoryName = reader.GetString(3),
        AmountPaise = reader.GetInt64(4),
        PaymentMethod = (CollectionMode)reader.GetInt32(5),
        Description = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
        IsPersonalWithdrawal = reader.GetInt32(7) == 1,
        CreatedAt = ParseTimestamp(reader.GetString(8))
    };

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
