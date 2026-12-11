using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Core.Reports;
using AgriMunim.Data;
using AgriMunim.Data.Reports;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class ExpensesView : UserControl
{
    private readonly AppSession _session;
    private readonly ExpenseRepository _expenses;
    private List<ExpenseCategory> _categories = new();
    private List<ExpenseRow> _rows = new();
    private bool _loading;

    public ExpensesView(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _expenses = new ExpenseRepository(session.Database);

        Localize();
        ResetFilters();

        try
        {
            ReloadCategories();
            Refresh();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void Localize()
    {
        Heading.Text = _session.T("nav.expenses");
        AddButton.Content = _session.T("exp.add");
        PersonalButton.Content = _session.T("exp.personalWithdrawal");
        ExportButton.Content = _session.T("common.export");
        TodayLabel.Text = _session.T("exp.today");
        MonthLabel.Text = _session.T("exp.thisMonth");
        PersonalLabel.Text = _session.T("exp.personal");
        CategorySummaryLabel.Text = _session.T("exp.categorySummary");
        CategorySummaryEmpty.Text = _session.T("common.noRows");
        FromLabel.Text = _session.T("common.from");
        ToLabel.Text = _session.T("common.to");
        CategoryFilterLabel.Text = _session.T("common.category");
        MethodFilterLabel.Text = _session.T("common.paymentMethod");
        HistoryLabel.Text = _session.T("exp.history");
        NoRowsText.Text = _session.T("common.noRows");

        DateColumn.Header = _session.T("common.date");
        CategoryColumn.Header = _session.T("common.category");
        DescriptionColumn.Header = _session.T("common.description");
        AmountColumn.Header = _session.T("rep.col.amount");
        MethodColumn.Header = _session.T("common.paymentMethod");
        ActionColumn.Header = string.Empty;
    }

    private void ResetFilters()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        _loading = true;
        FromDate.SelectedDate = monthStart.ToDateTime(TimeOnly.MinValue);
        ToDate.SelectedDate = today.ToDateTime(TimeOnly.MinValue);
        MethodFilter.ItemsSource = MethodOptions();
        MethodFilter.SelectedIndex = 0;
        _loading = false;
    }

    private void ReloadCategories()
    {
        _categories = _expenses.Categories().ToList();

        var selected = (CategoryFilter.SelectedItem as UiOption)?.Value;

        _loading = true;
        var options = new List<UiOption> { new() { Text = _session.T("exp.allCategories"), Value = null } };
        options.AddRange(_categories.Select(c => new UiOption { Text = c.Name, Value = c.Id }));
        CategoryFilter.ItemsSource = options;
        CategoryFilter.SelectedIndex = 0;
        if (selected is long id)
        {
            CategoryFilter.SelectedItem = options.FirstOrDefault(o => o.Value is long value && value == id);
        }

        _loading = false;
    }

    private List<UiOption> MethodOptions()
    {
        return new List<UiOption>
        {
            new() { Text = _session.T("exp.allMethods"), Value = null },
            new() { Text = _session.T("common.cash"), Value = CollectionMode.Cash },
            new() { Text = _session.T("common.upi"), Value = CollectionMode.Upi },
            new() { Text = _session.T("common.bankTransfer"), Value = CollectionMode.BankTransfer },
            new() { Text = _session.T("common.card"), Value = CollectionMode.Card }
        };
    }

    private void OnFilterChanged(object sender, EventArgs e)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            Refresh();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void Refresh()
    {
        if (_session is null)
        {
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);

        var from = DateOnly.FromDateTime(FromDate.SelectedDate ?? today.ToDateTime(TimeOnly.MinValue));
        var to = DateOnly.FromDateTime(ToDate.SelectedDate ?? today.ToDateTime(TimeOnly.MinValue));
        if (from > to)
        {
            (from, to) = (to, from);
        }

        var categoryId = (CategoryFilter.SelectedItem as UiOption)?.Value as long?;
        var method = (MethodFilter.SelectedItem as UiOption)?.Value as CollectionMode?;

        var filter = new ExpenseFilter
        {
            From = from,
            To = to,
            CategoryId = categoryId,
            PaymentMethod = method,
            IncludePersonalWithdrawals = true
        };

        var records = _expenses.List(filter)
            .OrderByDescending(e => e.Date)
            .ThenByDescending(e => e.Id)
            .ToList();

        _rows = records.Select(e => new ExpenseRow
        {
            Expense = e,
            DateText = e.Date.ToString("dd MMM yyyy", CultureInfo.CurrentCulture),
            CategoryName = e.CategoryName,
            Description = e.Description,
            AmountText = Amount.Format(e.AmountPaise),
            MethodText = MethodText(e.PaymentMethod),
            ActionText = _session.T("common.view")
        }).ToList();

        ExpensesGrid.ItemsSource = _rows;
        NoRowsText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExpensesGrid.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        TodayValue.Text = Amount.Format(_expenses.TodayTotal(today));
        MonthValue.Text = Amount.Format(_expenses.MonthTotal(today.Year, today.Month));
        var monthTotals = _expenses.Totals(monthStart, monthEnd);
        PersonalValue.Text = Amount.Format(monthTotals.PersonalWithdrawalPaise);

        var summary = _expenses.TotalsByCategory(from, to, includePersonal: true)
            .Where(c => c.AmountPaise != 0)
            .Select(c => new CategorySummaryRow
            {
                Name = c.CategoryName,
                AmountText = Amount.Format(c.AmountPaise)
            })
            .ToList();
        CategorySummaryItems.ItemsSource = summary;
        CategorySummaryEmpty.Visibility = summary.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void OnAddExpense(object sender, RoutedEventArgs e)
    {
        OpenDialog(null);
    }

    private void OnAddPersonal(object sender, RoutedEventArgs e)
    {
        try
        {
            var personal = _categories.FirstOrDefault(c => c.IsPersonalWithdrawal);
            if (personal is null)
            {
                _expenses.AddCategory("Personal Withdrawal", true);
                _categories = _expenses.Categories().ToList();
                personal = _categories.FirstOrDefault(c => c.IsPersonalWithdrawal);
            }

            if (personal is null)
            {
                ShowError(new InvalidOperationException("The personal withdrawal category is missing."));
                return;
            }

            OpenDialog(null, personal: true);
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void OnEditExpense(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExpenseRow row })
        {
            OpenDialog(row.Expense);
        }
    }

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ExpensesGrid.SelectedItem is ExpenseRow row)
        {
            OpenDialog(row.Expense);
        }
    }

    private void OpenDialog(Expense? existing, bool personal = false)
    {
        try
        {
            var dialog = new ExpenseDialog(_session, _expenses, _categories, existing, personal)
            {
                Owner = Window.GetWindow(this)
            };

            if (dialog.ShowDialog() == true)
            {
                ReloadCategories();
                Refresh();
            }
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        try
        {
            var from = DateOnly.FromDateTime(FromDate.SelectedDate ?? DateTime.Today);
            var to = DateOnly.FromDateTime(ToDate.SelectedDate ?? DateTime.Today);
            if (from > to)
            {
                (from, to) = (to, from);
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = _session.T("common.export"),
                Filter = "CSV (*.csv)|*.csv",
                DefaultExt = ".csv",
                FileName = $"AgriMunim_Expenses_{from:yyyyMMdd}_{to:yyyyMMdd}.csv",
                AddExtension = true,
                OverwritePrompt = true
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            {
                return;
            }

            var moneyTotal = _rows.Sum(r => r.Expense.AmountPaise);
            var document = new ReportDocument(
                _session.T("exp.history"),
                _session.Profile.ShopName,
                $"{from:dd MMM yyyy} – {to:dd MMM yyyy}",
                BuildFilterDescription(from, to),
                new[]
                {
                    new ReportSection(
                        _session.T("exp.history"),
                        new[]
                        {
                            ReportColumn.Text(_session.T("common.date")),
                            ReportColumn.Text(_session.T("common.category")),
                            ReportColumn.Text(_session.T("common.description")),
                            ReportColumn.Money(_session.T("rep.col.amount")),
                            ReportColumn.Text(_session.T("common.paymentMethod"))
                        },
                        _rows.Select(r => ReportRow.Of(
                            ReportCell.FromText(r.DateText),
                            ReportCell.FromText(r.CategoryName),
                            ReportCell.FromText(r.Description),
                            ReportCell.FromMoney(r.Expense.AmountPaise),
                            ReportCell.FromText(r.MethodText))).ToList(),
                        ReportRow.Of(
                            ReportCell.Empty,
                            ReportCell.Empty,
                            ReportCell.FromText(_session.T("common.total")),
                            ReportCell.FromMoney(moneyTotal),
                            ReportCell.Empty))
                });

            using var stream = new FileStream(dialog.FileName, FileMode.Create, FileAccess.Write);
            CsvExport.Write(document, stream);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("ExpensesExport", ex.ToString());
            MessageBox.Show(
                Window.GetWindow(this),
                _session.T("common.exportFailed"),
                _session.T("common.error"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private string BuildFilterDescription(DateOnly from, DateOnly to)
    {
        var category = (CategoryFilter.SelectedItem as UiOption)?.Text ?? _session.T("exp.allCategories");
        var method = (MethodFilter.SelectedItem as UiOption)?.Text ?? _session.T("exp.allMethods");
        return $"{_session.T("rep.showingFilters")}: {from:dd MMM yyyy} – {to:dd MMM yyyy} · " +
               $"{_session.T("common.category")}: {category} · {_session.T("common.paymentMethod")}: {method}";
    }

    private string MethodText(CollectionMode mode) => mode switch
    {
        CollectionMode.Cash => _session.T("common.cash"),
        CollectionMode.Upi => _session.T("common.upi"),
        CollectionMode.BankTransfer => _session.T("common.bankTransfer"),
        CollectionMode.Card => _session.T("common.card"),
        _ => mode.ToString()
    };

    private void ShowError(Exception ex)
    {
        _session.Logger.Error("Expenses", ex.ToString());
        ErrorText.Text = _session.T("common.loadFailed");
        ErrorText.Visibility = Visibility.Visible;
        ExpensesGrid.ItemsSource = null;
        NoRowsText.Visibility = Visibility.Collapsed;
        TodayValue.Text = _session.T("common.notAvailable");
        MonthValue.Text = _session.T("common.notAvailable");
        PersonalValue.Text = _session.T("common.notAvailable");
        CategorySummaryItems.ItemsSource = null;
        CategorySummaryEmpty.Visibility = Visibility.Collapsed;
    }
}

public sealed class ExpenseRow
{
    public Expense Expense { get; init; } = new();
    public string DateText { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string AmountText { get; init; } = string.Empty;
    public string MethodText { get; init; } = string.Empty;
    public string ActionText { get; init; } = string.Empty;
}

public sealed class CategorySummaryRow
{
    public string Name { get; init; } = string.Empty;
    public string AmountText { get; init; } = string.Empty;
}
