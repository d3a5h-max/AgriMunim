using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Business;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Gst;
using AgriMunim.Core.Localization;
using AgriMunim.Core.Security;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class SetupWindow : Window
{
    private readonly AppSession _session;
    private readonly List<UIElement> _steps;
    private int _index;

    public SetupWindow(AppSession session)
    {
        InitializeComponent();
        _session = session;

        _steps = new List<UIElement> { StepWelcome, StepShop, StepType, StepGst, StepPreferences, StepSummary };
        StateCombo.ItemsSource = IndianState.All;
        TypeRetail.IsChecked = true;
        GstRegular.IsChecked = true;

        foreach (var language in new[] { AppLanguage.English, AppLanguage.Marathi, AppLanguage.Hindi })
        {
            var item = new ComboBoxItem { Content = LanguageName(language), Tag = language };
            AppLanguageCombo.Items.Add(item);
            InvoiceLanguageCombo.Items.Add(new ComboBoxItem { Content = LanguageName(language), Tag = language });
        }
        AppLanguageCombo.SelectedIndex = 0;
        InvoiceLanguageCombo.SelectedIndex = 1;

        LoadWizardText();
        ShowStep(0);
    }

    private static string LanguageName(AppLanguage language) => language switch
    {
        AppLanguage.Marathi => "मराठी",
        AppLanguage.Hindi => "हिंदी",
        _ => "English"
    };

    private AppLanguage SelectedAppLanguage =>
        (AppLanguage)((ComboBoxItem)AppLanguageCombo.SelectedItem).Tag;

    private AppLanguage SelectedInvoiceLanguage =>
        (AppLanguage)((ComboBoxItem)InvoiceLanguageCombo.SelectedItem).Tag;

    private void LoadWizardText()
    {
        var language = SelectedAppLanguage;
        WelcomeTitle.Text = AppStrings.T(language, "setup.welcome.title");
        WelcomeBody.Text = AppStrings.T(language, "setup.welcome.body");
        ShopTitle.Text = AppStrings.T(language, "setup.shop.title");
        TypeTitle.Text = AppStrings.T(language, "setup.type.title");
        GstTitle.Text = AppStrings.T(language, "setup.gst.title");
        PrefsTitle.Text = AppStrings.T(language, "setup.prefs.title");
        SummaryTitle.Text = AppStrings.T(language, "setup.done.title");
        SummaryBody.Text = AppStrings.T(language, "setup.done.body");
        NextButton.Content = _index == 0
            ? AppStrings.T(language, "setup.start")
            : _index == _steps.Count - 1
                ? AppStrings.T(language, "setup.finish")
                : AppStrings.T(language, "common.next");
        BackButton.Content = AppStrings.T(language, "common.back");
        FinancialYearBox.Text = FinancialYear.Containing(DateOnly.FromDateTime(DateTime.Today)).Label;
    }

    private void ShowStep(int index)
    {
        _index = index;
        for (var i = 0; i < _steps.Count; i++)
        {
            _steps[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        }

        StepLabel.Text = $"Step {index + 1} of {_steps.Count}";
        BackButton.Visibility = index == 0 ? Visibility.Collapsed : Visibility.Visible;
        ErrorText.Text = string.Empty;
        LoadWizardText();

        if (index == _steps.Count - 1) SummaryDetails.Text = BuildSummary();
    }

    private void OnAppLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppLanguageCombo.SelectedItem is null) return;
        LoadWizardText();
    }

    private void OnGstChanged(object sender, RoutedEventArgs e)
    {
        if (GstinBox is null) return;
        var registered = GstRegular.IsChecked == true || GstComposition.IsChecked == true;
        GstinBox.IsEnabled = registered;
        if (!registered) GstinBox.Text = string.Empty;
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (_index > 0) ShowStep(_index - 1);
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (_index == _steps.Count - 1)
        {
            Finish();
            return;
        }

        var error = Validate(_index);
        if (error is not null)
        {
            ErrorText.Text = error;
            return;
        }

        ShowStep(_index + 1);
    }

    private string? Validate(int index)
    {
        var language = SelectedAppLanguage;

        if (index == 1)
        {
            if (string.IsNullOrWhiteSpace(ShopNameBox.Text)) return "Shop name is required.";
            if (string.IsNullOrWhiteSpace(OwnerBox.Text)) return "Owner name is required.";
            if (!IsMobile(MobileBox.Text)) return "Mobile number must be 10 digits starting with 6, 7, 8 or 9.";
            if (PinBox.Text.Length > 0 && PinBox.Text.Length != 6) return "PIN code must be 6 digits.";
            if (StateCombo.SelectedItem is null) return "Please select the state.";
        }

        if (index == 3)
        {
            if (GstRegular.IsChecked == true || GstComposition.IsChecked == true)
            {
                var check = Gstin.Validate(GstinBox.Text);
                if (check == GstinCheck.WrongLength || check == GstinCheck.WrongFormat)
                    return AppStrings.T(language, "setup.gst.invalid");
                if (check == GstinCheck.WrongChecksum)
                    return AppStrings.T(language, "setup.gst.checksum");
            }
        }

        if (index == 4)
        {
            var pin = NewPinBox.Password;
            var confirm = ConfirmPinBox.Password;
            if (pin.Length == 0 && confirm.Length == 0) return null;
            if (!PinHasher.IsAcceptablePin(pin)) return "PIN must be 4 to 6 digits.";
            if (pin != confirm) return "The two PIN entries do not match.";
        }

        return null;
    }

    private static bool IsMobile(string text) =>
        text.Length == 10 && text.All(char.IsAsciiDigit) && "6789".Contains(text[0]);

    private string BuildSummary()
    {
        var lines = new List<string>
        {
            $"Shop: {ShopNameBox.Text.Trim()}",
            $"Owner: {OwnerBox.Text.Trim()}",
            $"Mobile: {MobileBox.Text.Trim()}",
            $"State: {((IndianStateOption)StateCombo.SelectedItem).Name}",
            $"Business type: {(TypeRetailWholesale.IsChecked == true ? "Retail + Wholesale" : "Retail")}",
            $"GST: {GstStatusText()}",
            $"Financial year: {FinancialYearBox.Text}",
            $"Invoice prefix: {PrefixBox.Text.Trim().ToUpperInvariant()}",
            $"Owner PIN: {(NewPinBox.Password.Length > 0 ? "Set" : "Not set")}"
        };
        return string.Join(Environment.NewLine, lines);
    }

    private string GstStatusText()
    {
        if (GstUnregistered.IsChecked == true) return "Not registered";
        var label = GstComposition.IsChecked == true ? "Composition" : "Registered";
        return $"{label} ({GstinBox.Text.Trim().ToUpperInvariant()})";
    }

    private void Finish()
    {
        for (var i = 1; i <= 4; i++)
        {
            var error = Validate(i);
            if (error is not null)
            {
                ErrorText.Text = error;
                ShowStep(i);
                return;
            }
        }

        var state = (IndianStateOption)StateCombo.SelectedItem;
        var registration = GstUnregistered.IsChecked == true
            ? GstRegistrationType.Unregistered
            : GstComposition.IsChecked == true
                ? GstRegistrationType.Composition
                : GstRegistrationType.Regular;

        var profile = new BusinessProfile
        {
            ShopName = ShopNameBox.Text.Trim(),
            OwnerName = OwnerBox.Text.Trim(),
            MobileNumber = MobileBox.Text.Trim(),
            AddressLine1 = AddressBox.Text.Trim(),
            City = CityBox.Text.Trim(),
            PinCode = PinBox.Text.Trim(),
            StateCode = state.Code,
            GstRegistrationType = registration,
            Gstin = registration == GstRegistrationType.Unregistered ? null : GstinBox.Text.Trim().ToUpperInvariant(),
            BusinessType = TypeRetailWholesale.IsChecked == true
                ? BusinessType.RetailerAndWholesaler
                : BusinessType.Retailer,
            Language = SelectedAppLanguage,
            InvoiceLanguage = SelectedInvoiceLanguage,
            InvoicePrefix = string.IsNullOrWhiteSpace(PrefixBox.Text) ? "INV" : PrefixBox.Text.Trim().ToUpperInvariant(),
            PaperSize = (PaperCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "A4",
            FinancialYear = FinancialYearBox.Text
        };

        try
        {
            _session.SaveProfile(profile);
            if (NewPinBox.Password.Length > 0) _session.SetPin(NewPinBox.Password);
            _session.Logger.Info("Setup", $"Business profile created for state {state.Code}");
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Setup", ex.ToString());
            ErrorText.Text = "Setup could not be saved. Nothing was saved. Details are in the error log.";
            return;
        }

        DialogResult = true;
    }
}
