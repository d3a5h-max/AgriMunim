using AgriMunim.Core.Domain;
using AgriMunim.Data;
using Xunit;

namespace AgriMunim.Tests;

public sealed class ExpenseRepositoryTests : IDisposable
{
    private readonly TestShop _shop = new();

    public void Dispose() => _shop.Dispose();

    [Fact]
    public void Migration_seeds_standard_categories_once()
    {
        _shop.Database.Migrate();

        var categories = _shop.Expenses.Categories();

        foreach (var name in new[]
                 {
                     "Rent", "Electricity", "Salaries", "Transport/Loading",
                     "Packaging and Stationery", "Fuel", "Repairs", "Other"
                 })
        {
            Assert.Contains(categories, category => category.Name == name);
        }

        Assert.True(categories.Count >= 12);
        Assert.Single(categories, category => category.Name == "Personal Withdrawal" && category.IsPersonalWithdrawal);
        Assert.All(categories, category => Assert.True(category.IsSystem));
        Assert.Equal(categories.Count, categories.Select(category => category.Name.ToLowerInvariant()).Distinct().Count());
    }

    [Fact]
    public void Add_list_and_filter_expenses()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var rent = _shop.CategoryId("Rent");
        var fuel = _shop.CategoryId("Fuel");

        var first = _shop.AddExpense(rent, today.AddDays(-2), 12_500, CollectionMode.Cash, "Shop rent balance");
        var second = _shop.AddExpense(fuel, today.AddDays(-1), 3_000, CollectionMode.Upi, "Tractor diesel");
        var third = _shop.AddExpense(fuel, today, 1_750, CollectionMode.Cash, "Bike fuel");

        Assert.True(first.Id > 0);
        Assert.Equal(12_500, first.AmountPaise);
        Assert.Equal("Rent", first.CategoryName);
        Assert.False(first.IsPersonalWithdrawal);

        var all = _shop.Expenses.List(new ExpenseFilter { From = today.AddDays(-2), To = today });
        Assert.Equal(new[] { third.Id, second.Id, first.Id }, all.Select(row => row.Id));

        var fuelOnly = _shop.Expenses.List(new ExpenseFilter { CategoryId = fuel });
        Assert.Equal(2, fuelOnly.Count);
        Assert.All(fuelOnly, row => Assert.Equal(fuel, row.CategoryId));

        var cashOnly = _shop.Expenses.List(new ExpenseFilter { PaymentMethod = CollectionMode.Cash, From = today.AddDays(-2), To = today });
        Assert.Equal(2, cashOnly.Count);
        Assert.All(cashOnly, row => Assert.Equal(CollectionMode.Cash, row.PaymentMethod));

        var range = _shop.Expenses.List(new ExpenseFilter { From = today.AddDays(-1), To = today.AddDays(-1) });
        Assert.Single(range);
        Assert.Equal(second.Id, range[0].Id);
    }

    [Fact]
    public void Add_rejects_invalid_expenses()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var rent = _shop.CategoryId("Rent");
        var personal = _shop.CategoryId("Personal Withdrawal");

        Assert.Throws<InvalidOperationException>(() =>
            _shop.AddExpense(rent, today, 0));

        Assert.Throws<InvalidOperationException>(() =>
            _shop.Expenses.Add(new ExpenseDraft { CategoryId = 999_999, Date = today, AmountPaise = 100 }));

        Assert.Throws<InvalidOperationException>(() =>
            _shop.Expenses.Add(new ExpenseDraft
            {
                CategoryId = rent,
                Date = today,
                AmountPaise = 100,
                PaymentMethod = (CollectionMode)99
            }));

        Assert.Throws<InvalidOperationException>(() =>
            _shop.AddExpense(rent, today.AddDays(1), 100));

        Assert.Throws<InvalidOperationException>(() =>
            _shop.AddExpense(personal, today, 100, CollectionMode.Upi));
    }

    [Fact]
    public void Update_revalidates_and_moves_personal_flag_from_category()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var rent = _shop.CategoryId("Rent");
        var personal = _shop.CategoryId("Personal Withdrawal");
        var expense = _shop.AddExpense(rent, today, 5_000, CollectionMode.Cash, "Rent");

        _shop.Expenses.Update(expense.Id, new ExpenseDraft
        {
            CategoryId = personal,
            Date = today,
            AmountPaise = 7_500,
            PaymentMethod = CollectionMode.Cash,
            Description = "Owner draw"
        });

        var updated = _shop.Expenses.Get(expense.Id)!;
        Assert.Equal(personal, updated.CategoryId);
        Assert.Equal(7_500, updated.AmountPaise);
        Assert.True(updated.IsPersonalWithdrawal);

        Assert.Throws<InvalidOperationException>(() =>
            _shop.Expenses.Update(expense.Id, new ExpenseDraft { CategoryId = rent, Date = today, AmountPaise = 0 }));
    }

    [Fact]
    public void Custom_category_is_case_insensitive_unique()
    {
        var id = _shop.Expenses.AddCategory("Shop Cleaning");
        Assert.True(id > 0);

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => _shop.Expenses.AddCategory("shop cleaning"));
    }

    [Fact]
    public void Today_month_category_and_method_totals_exclude_personal_withdrawals()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var lastMonth = monthStart.AddDays(-1);
        var inMonthMarker = today.Day == 1 ? lastMonth.AddDays(-1) : monthStart;
        var rent = _shop.CategoryId("Rent");
        var fuel = _shop.CategoryId("Fuel");
        var personal = _shop.CategoryId("Personal Withdrawal");

        var seeded = new (DateOnly Date, long Amount, bool Personal)[]
        {
            (today, 10_000, false),
            (today, 2_000, false),
            (today, 3_000, false),
            (today, 50_000, true),
            (inMonthMarker, 4_000, false),
            (lastMonth, 99_000, false)
        };

        _shop.AddExpense(rent, today, 10_000, CollectionMode.Cash);
        _shop.AddExpense(fuel, today, 2_000, CollectionMode.Cash);
        _shop.AddExpense(fuel, today, 3_000, CollectionMode.Upi);
        _shop.AddExpense(personal, today, 50_000, CollectionMode.Cash);
        _shop.AddExpense(rent, inMonthMarker, 4_000, CollectionMode.Cash);
        _shop.AddExpense(rent, lastMonth, 99_000, CollectionMode.Cash);

        Assert.Equal(15_000, _shop.Expenses.TodayTotal(today));

        var expectedMonth = seeded
            .Where(row => !row.Personal && row.Date.Year == today.Year && row.Date.Month == today.Month)
            .Sum(row => row.Amount);
        Assert.Equal(expectedMonth, _shop.Expenses.MonthTotal(today.Year, today.Month));

        var totals = _shop.Expenses.Totals(today, today);
        Assert.Equal(15_000, totals.BusinessExpensePaise);
        Assert.Equal(50_000, totals.PersonalWithdrawalPaise);
        Assert.Equal(4, totals.TransactionCount);

        var byCategory = _shop.Expenses.TotalsByCategory(today, today);
        Assert.Equal(10_000, byCategory.Single(row => row.CategoryId == rent).AmountPaise);
        Assert.Equal(5_000, byCategory.Single(row => row.CategoryId == fuel).AmountPaise);
        Assert.DoesNotContain(byCategory, row => row.IsPersonalWithdrawal);

        var includingPersonal = _shop.Expenses.TotalsByCategory(today, today, includePersonal: true);
        Assert.Contains(includingPersonal, row => row.CategoryId == personal && row.AmountPaise == 50_000);

        var byMethod = _shop.Expenses.TotalsByMethod(today, today);
        Assert.Equal(12_000, byMethod.Single(row => row.PaymentMethod == CollectionMode.Cash).AmountPaise);
        Assert.Equal(3_000, byMethod.Single(row => row.PaymentMethod == CollectionMode.Upi).AmountPaise);
    }
}
