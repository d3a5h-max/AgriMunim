using System.Windows;
using System.Windows.Controls;
using AgriMunim.Core.Domain;
using AgriMunim.Desktop.Services;
using AgriMunim.Desktop.Views;

namespace AgriMunim.Desktop;

public partial class MainWindow : Window
{
    private readonly AppSession _session;
    private readonly List<(string TitleKey, string? Phase, Button Button)> _nav = new();
    private bool _loading = true;

    public MainWindow(AppSession session)
    {
        InitializeComponent();
        _session = session;

        SidebarShop.Text = $"{session.Profile.ShopName} - {session.Profile.City}".Trim(' ', '-');
        ShopLine.Text = $"{session.Profile.ShopName} - {session.T("top.db")}";
        OfflineBadge.Text = session.T("top.offline");
        LockButton.Content = session.T("top.lock");
        VersionText.Text = "Version 1.0 - Phase 1";

        BuildNavigation();
        BuildLanguages();

        _loading = false;
        Show(0);
    }

    private void BuildNavigation()
    {
        Add("nav.dashboard", null);
        Add("nav.billing", null);
        Add("nav.udhaar", null);
        Add("nav.stock", null);
        Add("nav.purchases", null);
        Add("nav.farmers", null);
        Add("nav.suppliers", null);
        Add("nav.expenses", null);
        Add("nav.reports", null);
        Add("nav.ai", null);
        Add("nav.settings", null);
        Add("nav.support", null);
    }

    private void Add(string titleKey, string? phase)
    {
        var button = new Button
        {
            Content = _session.T(titleKey),
            Style = (Style)FindResource("NavButton"),
            Margin = new Thickness(0, 1, 0, 1)
        };
        var index = _nav.Count;
        button.Click += (_, _) => Show(index);
        _nav.Add((titleKey, phase, button));
        NavPanel.Children.Add(button);
    }

    private void BuildLanguages()
    {
        foreach (var language in new[] { AppLanguage.English, AppLanguage.Marathi, AppLanguage.Hindi })
        {
            LanguageCombo.Items.Add(new ComboBoxItem
            {
                Content = language switch
                {
                    AppLanguage.Marathi => "मराठी",
                    AppLanguage.Hindi => "हिंदी",
                    _ => "English"
                },
                Tag = language
            });
        }

        foreach (ComboBoxItem item in LanguageCombo.Items)
        {
            if ((AppLanguage)item.Tag == _session.Profile.Language)
            {
                LanguageCombo.SelectedItem = item;
                break;
            }
        }
    }

    public void ShowPage(string titleKey)
    {
        var index = _nav.FindIndex(entry => entry.TitleKey == titleKey);
        if (index < 0)
        {
            return;
        }

        Show(index);
    }

    private void Show(int index)
    {
        var (titleKey, phase, _) = _nav[index];
        PageTitle.Text = _session.T(titleKey);
        ContentHost.Content = Build(titleKey, phase);

        for (var i = 0; i < _nav.Count; i++)
        {
            _nav[i].Button.Background = i == index
                ? (System.Windows.Media.Brush)FindResource("Brand")
                : System.Windows.Media.Brushes.Transparent;
        }
    }

    private UserControl Build(string titleKey, string? phase)
    {
        switch (titleKey)
        {
            case "nav.dashboard":
                return new DashboardView(_session);
            case "nav.stock":
                return new StockView(_session);
            case "nav.billing":
                return new BillingView(_session);
            case "nav.farmers":
                return new CustomersView(_session);
            case "nav.udhaar":
                return new UdhaarView(_session);
            case "nav.purchases":
                return new PurchasesView(_session);
            case "nav.suppliers":
                return new SuppliersView(_session);
            case "nav.expenses":
                return new ExpensesView(_session);
            case "nav.reports":
                return new ReportsView(_session);
            case "nav.settings":
                return new SettingsView(_session);
            case "nav.support":
                return new SupportView(_session);
            case "nav.ai":
                return new AiSahayakView(_session);
            default:
                return new PlannedView(
                    _session.T(titleKey),
                    string.Format(_session.T("planned.body"), phase ?? string.Empty));
        }
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LanguageCombo.SelectedItem is not ComboBoxItem item) return;

        var language = (AppLanguage)item.Tag;
        if (language == _session.Profile.Language) return;

        var profile = _session.Profile;
        profile.Language = language;

        try
        {
            _session.SaveProfile(profile);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Language", ex.ToString());
            return;
        }

        var next = new MainWindow(_session);
        Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void OnLock(object sender, RoutedEventArgs e)
    {
        if (!_session.PinRequired)
        {
            MessageBox.Show(
                "No owner PIN is set. Add one in Settings to lock the app.",
                "AgriMunim",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        new LockWindow(_session).ShowDialog();
    }
}
