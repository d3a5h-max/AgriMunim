namespace AgriMunim.Core.Domain;

/// <summary>A spend head. System categories are seeded by migration v6; owners may add custom ones.</summary>
public sealed class ExpenseCategory
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsSystem { get; set; }

    /// <summary>True for the owner's own cash withdrawal. Such rows never count as a business expense.</summary>
    public bool IsPersonalWithdrawal { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>One recorded expense. Money is integer paise and the date is a calendar date.</summary>
public sealed class Expense
{
    public long Id { get; set; }
    public DateOnly Date { get; set; }
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public long AmountPaise { get; set; }
    public CollectionMode PaymentMethod { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool IsPersonalWithdrawal { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Input to add or update an expense. The category decides the personal-withdrawal flag.</summary>
public sealed record ExpenseDraft
{
    public long CategoryId { get; init; }
    public DateOnly Date { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public long AmountPaise { get; init; }
    public CollectionMode PaymentMethod { get; init; } = CollectionMode.Cash;
    public string? Description { get; init; }
}

/// <summary>Filter for the expense register. A null range means no bound on that side.</summary>
public sealed record ExpenseFilter
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public long? CategoryId { get; init; }
    public CollectionMode? PaymentMethod { get; init; }
    public bool IncludePersonalWithdrawals { get; init; } = true;
}

public sealed record ExpenseCategoryTotal(long CategoryId, string CategoryName, bool IsPersonalWithdrawal, long AmountPaise);

public sealed record ExpenseMethodTotal(CollectionMode PaymentMethod, long AmountPaise);

/// <summary>Business-expense totals deliberately exclude personal withdrawals; those are reported separately.</summary>
public sealed record ExpenseTotals(
    DateOnly From,
    DateOnly To,
    long BusinessExpensePaise,
    long PersonalWithdrawalPaise,
    int TransactionCount)
{
    public long TotalOutflowPaise => BusinessExpensePaise + PersonalWithdrawalPaise;
}
