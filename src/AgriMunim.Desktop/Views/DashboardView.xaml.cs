using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AgriMunim.Core.Money;
using AgriMunim.Core.Reports;
using AgriMunim.Data;
using AgriMunim.Data.Reports;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class DashboardView : UserControl
{
    private const double MaxBarHeight = 112;

    private static readonly Brush OverdueBrush = new SolidColorBrush(Color.FromRgb(179, 38, 30));
    private static readonly Brush WarningBrush = new SolidColorBrush(Color.FromRgb(178, 106, 0));
    private static readonly Brush ExpiryBrush = new SolidColorBrush(Color.FromRgb(150, 88, 0));

    private readonly AppSession _session;
    private readonly ReportRepository _reports;
    private readonly CashPositionRepository _cash;
    private string _chartMode = "daily";

    public DashboardView(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _reports = new ReportRepository(session.Database);
        _cash = new CashPositionRepository(session.Database);

        Localize();
        ResetChartDates();
        Load();
    }

    private string T(string key) => _session.T(key);

    private void Localize()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        Heading.Text = T("dash.title");
        TodayCaption.Text = $"{T("common.today")} · {today:dd MMM yyyy}";
        SalesCardLabel.Text = T("dash.todaySales");
        CashCardLabel.Text = T("dash.cashReceived");
        UdhaarCardLabel.Text = T("dash.udhaarPending");
        ExpiryCardLabel.Text = T("dash.expiring");
        ChartLabel.Text = T("dash.chartTitle");
        DailyButton.Content = T("dash.daily");
        WeeklyButton.Content = T("dash.weekly");
        MonthlyButton.Content = T("dash.monthly");
        CustomButton.Content = T("dash.custom");
        ChartFromLabel.Text = T("common.from");
        ChartToLabel.Text = T("common.to");
        ChartApplyButton.Content = T("common.apply");
        NoChartText.Text = T("dash.noChart");
        OverdueLabel.Text = T("dash.overdue");
        TopProductsLabel.Text = T("dash.topProducts");
        AlertsLabel.Text = T("dash.alerts");
        NoAlertsText.Text = T("dash.noPendingAlerts");
        TopProductsEmptyText.Text = T("common.noRows");
        ErrorText.Text = T("dash.error");

        OverdueNameColumn.Header = T("common.name");
        OverdueAmountColumn.Header = T("rep.col.outstanding");
        OverdueDaysColumn.Header = T("dash.daysOverdue");
        OverdueActionColumn.Header = string.Empty;
        TopProductNameColumn.Header = T("rep.col.product");
        TopProductQtyColumn.Header = T("dash.qtySold");
        TopProductValueColumn.Header = T("rep.col.salesValue");

        SalesCardValue.Text = T("common.notAvailable");
        CashCardValue.Text = T("common.notAvailable");
        UdhaarCardValue.Text = T("common.notAvailable");
        ExpiryCardValue.Text = T("common.notAvailable");
    }

    private void ResetChartDates()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        ChartFrom.SelectedDate = today.AddDays(-6).ToDateTime(TimeOnly.MinValue);
        ChartTo.SelectedDate = today.ToDateTime(TimeOnly.MinValue);
    }

    private void Load()
    {
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var monthStart = new DateOnly(today.Year, today.Month, 1);

            var sales = _reports.Sales(today, today);
            var cash = _cash.TodayCash();
            var udhaar = _reports.Udhaar(today);
            var stock = _reports.Stock(today);
            var products = _reports.Products(monthStart, today);

            SalesCardValue.Text = Amount.Format(sales.NetPaise);
            CashCardValue.Text = Amount.Format(cash.CashInPaise);
            UdhaarCardValue.Text = Amount.Format(udhaar.TotalOutstandingPaise);
            ExpiryCardValue.Text = stock.NearExpiry.Count.ToString(CultureInfo.CurrentCulture);

            LoadOverdue(udhaar);
            LoadTopProducts(products);
            BuildAlerts(udhaar, stock);
            BuildChart();

            ErrorBanner.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void LoadOverdue(UdhaarReport udhaar)
    {
        var rows = udhaar.Invoices
            .Where(invoice => invoice.DaysOverdue > 0)
            .GroupBy(invoice => invoice.CustomerName)
            .Select(group => new OverdueCustomerRow
            {
                Name = group.First().CustomerName,
                OutstandingText = Amount.Format(group.Sum(invoice => invoice.BalancePaise)),
                DaysText = group.Max(invoice => invoice.DaysOverdue).ToString(CultureInfo.CurrentCulture),
                ActionText = T("common.view"),
                SortValue = group.Sum(invoice => invoice.BalancePaise)
            })
            .OrderByDescending(row => row.SortValue)
            .ToList();

        OverdueGrid.ItemsSource = rows;
        if (rows.Count == 0)
        {
            OverdueGrid.Visibility = Visibility.Collapsed;
            OverdueEmptyText.Text = udhaar.TotalOutstandingPaise == 0
                ? T("dash.zeroUdhaar")
                : T("dash.noOverdue");
            OverdueEmptyText.Visibility = Visibility.Visible;
        }
        else
        {
            OverdueGrid.Visibility = Visibility.Visible;
            OverdueEmptyText.Visibility = Visibility.Collapsed;
        }
    }

    private void LoadTopProducts(ProductReport report)
    {
        var rows = report.Rows
            .OrderByDescending(row => row.SalesValuePaise)
            .Take(5)
            .Select(row => new TopProductRow
            {
                Name = row.Name,
                QuantityText = $"{row.Quantity.ToString("0.###", CultureInfo.CurrentCulture)} {row.Unit}",
                ValueText = Amount.Format(row.SalesValuePaise)
            })
            .ToList();

        TopProductsGrid.ItemsSource = rows;
        TopProductsGrid.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        TopProductsEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildAlerts(UdhaarReport udhaar, StockReport stock)
    {
        var alerts = new List<DashboardAlert>();

        foreach (var group in udhaar.Invoices
                     .Where(invoice => invoice.DaysOverdue > 0)
                     .GroupBy(invoice => invoice.CustomerName)
                     .OrderByDescending(group => group.Sum(invoice => invoice.BalancePaise)))
        {
            var balance = group.Sum(invoice => invoice.BalancePaise);
            var days = group.Max(invoice => invoice.DaysOverdue);
            alerts.Add(new DashboardAlert
            {
                Severity = T("dash.alertUdhaar"),
                SeverityBrush = OverdueBrush,
                Title = group.First().CustomerName,
                Detail = string.Format(CultureInfo.CurrentCulture, T("dash.alertUdhaarDetail"),
                    Amount.Format(balance), days),
                TargetKey = "nav.udhaar"
            });
        }

        foreach (var row in stock.LowStock.OrderBy(row => row.Quantity))
        {
            alerts.Add(new DashboardAlert
            {
                Severity = T("dash.alertLowStock"),
                SeverityBrush = WarningBrush,
                Title = row.Name,
                Detail = string.Format(CultureInfo.CurrentCulture, T("dash.alertLowStockDetail"),
                    $"{row.Quantity.ToString("0.###", CultureInfo.CurrentCulture)} {row.Unit}",
                    row.MinimumStock.ToString("0.###", CultureInfo.CurrentCulture),
                    row.Unit),
                TargetKey = "nav.stock"
            });
        }

        foreach (var row in stock.NearExpiry.OrderByDescending(row => row.NearExpiryQuantity))
        {
            alerts.Add(new DashboardAlert
            {
                Severity = T("dash.alertExpiry"),
                SeverityBrush = ExpiryBrush,
                Title = row.Name,
                Detail = string.Format(CultureInfo.CurrentCulture, T("dash.alertExpiryDetail"),
                    row.NearExpiryQuantity.ToString("0.###", CultureInfo.CurrentCulture),
                    row.Unit),
                TargetKey = "nav.stock"
            });
        }

        var lastBackupText = _session.Settings.Get("backup_last_at");
        var remindDays = int.TryParse(_session.Settings.Get("backup_remind_days"), out var remindValue) ? remindValue : 15;
        var needsBackup = !DateTimeOffset.TryParse(lastBackupText, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var lastBackup)
            || (DateTimeOffset.UtcNow - lastBackup).TotalDays >= remindDays;

        if (needsBackup)
        {
            alerts.Add(new DashboardAlert
            {
                Severity = T("dash.alertBackup"),
                SeverityBrush = WarningBrush,
                Title = T("dash.alertBackupTitle"),
                Detail = DateTimeOffset.TryParse(lastBackupText, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var when)
                    ? string.Format(CultureInfo.CurrentCulture, T("dash.alertBackupDetail"),
                        (int)(DateTimeOffset.UtcNow - when).TotalDays)
                    : T("dash.alertBackupNever"),
                TargetKey = "nav.settings"
            });
        }

        AlertsItems.ItemsSource = alerts;
        NoAlertsText.Visibility = alerts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildChart()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var points = new List<ChartPoint>();

        if (_chartMode == "weekly")
        {
            var offset = ((int)today.DayOfWeek + 6) % 7;
            var monday = today.AddDays(-offset);
            var sunday = monday.AddDays(6);
            var byDay = _reports.Sales(monday, sunday).ByDay
                .ToDictionary(row => row.Date, row => row.NetPaise);
            for (var day = monday; day <= sunday; day = day.AddDays(1))
            {
                byDay.TryGetValue(day, out var value);
                points.Add(new ChartPoint { Label = WeekdayLabel(day), Value = value });
            }
        }
        else if (_chartMode == "monthly")
        {
            var firstMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(-5);
            var byMonth = _reports.Sales(firstMonth, today).ByDay
                .GroupBy(row => new DateOnly(row.Date.Year, row.Date.Month, 1))
                .ToDictionary(group => group.Key, group => group.Sum(row => row.NetPaise));
            for (var month = firstMonth; month <= today; month = month.AddMonths(1))
            {
                byMonth.TryGetValue(month, out var value);
                points.Add(new ChartPoint
                {
                    Label = month.ToString("MMM", CultureInfo.CurrentCulture),
                    Value = value
                });
            }
        }
        else if (_chartMode == "custom")
        {
            var from = DateOnly.FromDateTime(ChartFrom.SelectedDate ?? today.AddDays(-6).ToDateTime(TimeOnly.MinValue));
            var to = DateOnly.FromDateTime(ChartTo.SelectedDate ?? today.ToDateTime(TimeOnly.MinValue));
            if (from > to)
            {
                (from, to) = (to, from);
            }

            var report = _reports.Sales(from, to);
            if (to.DayNumber - from.DayNumber <= 30)
            {
                var byDay = report.ByDay.ToDictionary(row => row.Date, row => row.NetPaise);
                for (var day = from; day <= to; day = day.AddDays(1))
                {
                    byDay.TryGetValue(day, out var value);
                    points.Add(new ChartPoint { Label = day.ToString("dd MMM", CultureInfo.CurrentCulture), Value = value });
                }
            }
            else
            {
                var byDay = report.ByDay.ToDictionary(row => row.Date, row => row.NetPaise);
                for (var week = from; week <= to; week = week.AddDays(7))
                {
                    var end = week.AddDays(6) > to ? to : week.AddDays(6);
                    long value = 0;
                    for (var day = week; day <= end; day = day.AddDays(1))
                    {
                        if (byDay.TryGetValue(day, out var dayValue))
                        {
                            value += dayValue;
                        }
                    }

                    points.Add(new ChartPoint { Label = week.ToString("dd MMM", CultureInfo.CurrentCulture), Value = value });
                }
            }
        }
        else
        {
            var from = today.AddDays(-6);
            var byDay = _reports.Sales(from, today).ByDay
                .ToDictionary(row => row.Date, row => row.NetPaise);
            for (var day = from; day <= today; day = day.AddDays(1))
            {
                byDay.TryGetValue(day, out var value);
                points.Add(new ChartPoint { Label = day.ToString("dd MMM", CultureInfo.CurrentCulture), Value = value });
            }
        }

        var max = points.Count == 0 ? 0 : points.Max(point => point.Value);
        foreach (var point in points)
        {
            point.ValueText = point.Value > 0 ? Amount.Format(point.Value) : T("common.notAvailable");
            point.Tooltip = $"{point.Label}: {Amount.Format(point.Value)}";
            point.BarHeight = max == 0
                ? 0
                : point.Value == 0
                    ? 0
                    : Math.Max(3, point.Value / (double)max * MaxBarHeight);
        }

        SalesChart.ItemsSource = points;
        SalesChart.Visibility = max > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoChartText.Visibility = max > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private string WeekdayLabel(DateOnly day) => day.DayOfWeek switch
    {
        DayOfWeek.Monday => T("common.day.mon"),
        DayOfWeek.Tuesday => T("common.day.tue"),
        DayOfWeek.Wednesday => T("common.day.wed"),
        DayOfWeek.Thursday => T("common.day.thu"),
        DayOfWeek.Friday => T("common.day.fri"),
        DayOfWeek.Saturday => T("common.day.sat"),
        _ => T("common.day.sun")
    };

    private void OnChartDaily(object sender, RoutedEventArgs e)
    {
        _chartMode = "daily";
        CustomRangePanel.Visibility = Visibility.Collapsed;
        BuildChartSafely();
    }

    private void OnChartWeekly(object sender, RoutedEventArgs e)
    {
        _chartMode = "weekly";
        CustomRangePanel.Visibility = Visibility.Collapsed;
        BuildChartSafely();
    }

    private void OnChartMonthly(object sender, RoutedEventArgs e)
    {
        _chartMode = "monthly";
        CustomRangePanel.Visibility = Visibility.Collapsed;
        BuildChartSafely();
    }

    private void OnChartCustom(object sender, RoutedEventArgs e)
    {
        _chartMode = "custom";
        CustomRangePanel.Visibility = Visibility.Visible;
        BuildChartSafely();
    }

    private void OnChartApply(object sender, RoutedEventArgs e)
    {
        BuildChartSafely();
    }

    private void BuildChartSafely()
    {
        try
        {
            BuildChart();
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Dashboard", ex.ToString());
            SalesChart.Visibility = Visibility.Collapsed;
            NoChartText.Visibility = Visibility.Visible;
            NoChartText.Text = T("dash.error");
        }
    }

    private void OnSalesCard(object sender, RoutedEventArgs e) => Navigate("nav.billing");

    private void OnCashCard(object sender, RoutedEventArgs e) => Navigate("nav.billing");

    private void OnUdhaarCard(object sender, RoutedEventArgs e) => Navigate("nav.udhaar");

    private void OnExpiryCard(object sender, RoutedEventArgs e) => Navigate("nav.stock");

    private void OnOverdueView(object sender, RoutedEventArgs e) => Navigate("nav.udhaar");

    private void OnAlertClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DashboardAlert alert })
        {
            Navigate(alert.TargetKey);
        }
    }

    private void Navigate(string titleKey)
    {
        if (Window.GetWindow(this) is MainWindow main)
        {
            main.ShowPage(titleKey);
        }
    }

    private void ShowError(Exception ex)
    {
        _session.Logger.Error("Dashboard", ex.ToString());
        ErrorText.Text = T("dash.error");
        ErrorBanner.Visibility = Visibility.Visible;
        SalesCardValue.Text = T("common.notAvailable");
        CashCardValue.Text = T("common.notAvailable");
        UdhaarCardValue.Text = T("common.notAvailable");
        ExpiryCardValue.Text = T("common.notAvailable");
        SalesChart.ItemsSource = null;
        SalesChart.Visibility = Visibility.Collapsed;
        NoChartText.Visibility = Visibility.Collapsed;
        OverdueGrid.ItemsSource = null;
        OverdueGrid.Visibility = Visibility.Collapsed;
        OverdueEmptyText.Visibility = Visibility.Collapsed;
        TopProductsGrid.ItemsSource = null;
        TopProductsGrid.Visibility = Visibility.Collapsed;
        TopProductsEmptyText.Visibility = Visibility.Collapsed;
        AlertsItems.ItemsSource = null;
        NoAlertsText.Visibility = Visibility.Collapsed;
    }
}

public sealed class ChartPoint
{
    public string Label { get; init; } = string.Empty;
    public string ValueText { get; set; } = string.Empty;
    public string Tooltip { get; set; } = string.Empty;
    public long Value { get; init; }
    public double BarHeight { get; set; }
    public double BarWidth { get; init; } = 26;
}

public sealed class OverdueCustomerRow
{
    public string Name { get; init; } = string.Empty;
    public string OutstandingText { get; init; } = string.Empty;
    public string DaysText { get; init; } = string.Empty;
    public string ActionText { get; init; } = string.Empty;
    public long SortValue { get; init; }
}

public sealed class TopProductRow
{
    public string Name { get; init; } = string.Empty;
    public string QuantityText { get; init; } = string.Empty;
    public string ValueText { get; init; } = string.Empty;
}

public sealed class DashboardAlert
{
    public string Severity { get; init; } = string.Empty;
    public Brush SeverityBrush { get; init; } = Brushes.Gray;
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string TargetKey { get; init; } = "nav.dashboard";
}
