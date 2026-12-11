using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Data;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class ExpenseDialog : Window
{
    private readonly AppSession _session;
    private readonly ExpenseRepository _expenses;
    private readonly Expense? _existing;
    private readonly bool _personal;
    private List<ExpenseCategory> _categories = new();

    public ExpenseDialog(
        AppSession session,
        ExpenseRepository expenses,
        IReadOnlyList<ExpenseCategory> categories,
        Expense? existing = null,
        bool personal = false)
    {
        InitializeComponent();
        _session = session;
        _expenses = expenses;
        _existing = existing;
        _personal = personal || existing?.IsPersonalWithdrawal == true;
        _categories = categories.ToList();

        Localize();
        LoadCategories();
        LoadMethods();

        AmountBox.Text = existing is null ? string.Empty : Amount.FromPaise(existing.AmountPaise).ToString("0.00", CultureInfo.CurrentCulture);
        DateBox.SelectedDate = (existing?.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
        DescriptionBox.Text = existing?.Description ?? string.Empty;

        if (_personal)
        {
            CategoryCombo.IsEnabled = false;
            AddCategoryButton.Visibility = Visibility.Collapsed;
            AddCategoryPanel.Visibility = Visibility.Collapsed;
            MethodCombo.IsEnabled = false;
            MethodCombo.SelectedIndex = 0;
            ValidationText.Visibility = Visibility.Collapsed;
        }

        Loaded += (_, _) => AmountBox.Focus();
    }

    private void Localize()
    {
        Heading.Text = _existing is not null
            ? _session.T("exp.editTitle")
            : _personal ? _session.T("exp.personalTitle") : _session.T("exp.add");
        PersonalHintText.Text = _session.T("exp.personalHint");
        PersonalHint.Visibility = _personal ? Visibility.Visible : Visibility.Collapsed;
        AmountLabel.Text = _session.T("common.amount");
        CategoryLabel.Text = _session.T("common.category");
        DateLabel.Text = _session.T("common.date");
        MethodLabel.Text = _session.T("common.paymentMethod");
        DescriptionLabel.Text = _personal ? _session.T("exp.withdrawalNote") : _session.T("common.description");
        AddCategoryButton.Content = _session.T("exp.addCategory");
        NewCategoryLabel.Text = _session.T("exp.newCategory");
        SaveCategoryButton.Content = _session.T("exp.addCategory");
        CancelButton.Content = _session.T("common.close");
        SaveButton.Content = _session.T("common.save");
        ValidationText.Text = string.Empty;
    }

    private void LoadCategories()
    {
        var business = _categories.Where(c => !c.IsPersonalWithdrawal).ToList();
        var personalCategory = _categories.FirstOrDefault(c => c.IsPersonalWithdrawal);

        if (_personal)
        {
            business = personalCategory is null ? new List<ExpenseCategory>() : new List<ExpenseCategory> { personalCategory };
        }

        CategoryCombo.ItemsSource = business
            .Select(c => new UiOption { Text = c.Name, Value = c.Id })
            .ToList();

        var wanted = _existing?.CategoryId ?? personalCategory?.Id;
        CategoryCombo.SelectedItem = CategoryCombo.Items
            .Cast<UiOption>()
            .FirstOrDefault(o => wanted is not null && (long)o.Value! == wanted.Value);
        if (CategoryCombo.SelectedItem is null && CategoryCombo.Items.Count > 0)
        {
            CategoryCombo.SelectedIndex = 0;
        }
    }

    private void LoadMethods()
    {
        MethodCombo.ItemsSource = new List<UiOption>
        {
            new() { Text = _session.T("common.cash"), Value = CollectionMode.Cash },
            new() { Text = _session.T("common.upi"), Value = CollectionMode.Upi },
            new() { Text = _session.T("common.bankTransfer"), Value = CollectionMode.BankTransfer },
            new() { Text = _session.T("common.card"), Value = CollectionMode.Card }
        };

        var method = _existing?.PaymentMethod ?? CollectionMode.Cash;
        MethodCombo.SelectedItem = MethodCombo.Items
            .Cast<UiOption>()
            .FirstOrDefault(o => (CollectionMode)o.Value! == method);
        if (MethodCombo.SelectedItem is null)
        {
            MethodCombo.SelectedIndex = 0;
        }
    }

    private void OnShowAddCategory(object sender, RoutedEventArgs e)
    {
        AddCategoryPanel.Visibility = AddCategoryPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (AddCategoryPanel.Visibility == Visibility.Visible)
        {
            NewCategoryBox.Focus();
        }
    }

    private void OnAddCategory(object sender, RoutedEventArgs e)
    {
        var name = NewCategoryBox.Text.Trim();
        if (name.Length == 0 || name.Length > 60)
        {
            ShowValidation(_session.T("exp.validationCategoryName"));
            return;
        }

        try
        {
            var id = _expenses.AddCategory(name);
            _categories = _expenses.Categories().ToList();
            LoadCategories();
            CategoryCombo.SelectedItem = CategoryCombo.Items
                .Cast<UiOption>()
                .FirstOrDefault(o => (long)o.Value! == id);
            NewCategoryBox.Text = string.Empty;
            AddCategoryPanel.Visibility = Visibility.Collapsed;
            ShowValidation(_session.T("exp.addedCategory"), false);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Expense", ex.ToString());
            ShowValidation(_session.T("common.saveFailed"));
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!TryParseAmount(AmountBox.Text, out var rupees) || rupees <= 0 || Amount.ToPaise(rupees) <= 0)
        {
            ShowValidation(_session.T("exp.validationAmount"));
            AmountBox.Focus();
            return;
        }

        if (CategoryCombo.SelectedItem is not UiOption categoryOption || categoryOption.Value is not long categoryId)
        {
            ShowValidation(_session.T("exp.validationCategory"));
            return;
        }

        var date = DateBox.SelectedDate is { } chosen
            ? DateOnly.FromDateTime(chosen)
            : default;
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (date == default || date > today || date < new DateOnly(2000, 1, 1))
        {
            ShowValidation(_session.T("exp.validationDate"));
            return;
        }

        var description = DescriptionBox.Text.Trim();
        if (description.Length > 500)
        {
            ShowValidation(_session.T("exp.validationDescription"));
            return;
        }

        var method = MethodCombo.SelectedItem is UiOption methodOption && methodOption.Value is CollectionMode chosenMethod
            ? chosenMethod
            : CollectionMode.Cash;

        var draft = new ExpenseDraft
        {
            CategoryId = categoryId,
            Date = date,
            AmountPaise = Amount.ToPaise(rupees),
            PaymentMethod = method,
            Description = description.Length == 0 ? null : description
        };

        try
        {
            if (_existing is null)
            {
                _expenses.Add(draft);
            }
            else
            {
                _expenses.Update(_existing.Id, draft);
            }

            DialogResult = true;
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Expense", ex.ToString());
            ShowValidation(_session.T("common.saveFailed"));
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ShowValidation(string message, bool isError = true)
    {
        ValidationText.Text = message;
        ValidationText.Foreground = isError
            ? (System.Windows.Media.Brush)FindResource("Danger")
            : (System.Windows.Media.Brush)FindResource("BrandDark");
        ValidationText.Visibility = Visibility.Visible;
    }

    private static bool TryParseAmount(string text, out decimal amount)
    {
        var styles = NumberStyles.Number;
        return decimal.TryParse(text, styles, CultureInfo.CurrentCulture, out amount)
               || decimal.TryParse(text, styles, CultureInfo.InvariantCulture, out amount);
    }
}
