using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Money;
using AgriMunim.Core.Reports;
using AgriMunim.Data;
using AgriMunim.Data.Reports;
using AgriMunim.Desktop.Services;

namespace AgriMunim.Desktop.Views;

public partial class ReportsView : UserControl
{
    private static readonly (string Tag, string Key)[] ReportCatalog =
    {
        ("sales", "rep.sales"),
        ("products", "rep.products"),
        ("customers", "rep.customers"),
        ("udhaar", "rep.udhaar"),
        ("purchases", "rep.purchases"),
        ("suppliers", "rep.suppliers"),
        ("expenses", "rep.expenses"),
        ("stock", "rep.stock"),
        ("profit", "rep.profit"),
        ("returns", "rep.returns")
    };

    private readonly AppSession _session;
    private readonly ReportRepository _reports;
    private readonly ExpenseRepository _expenses;

    private string? _report;
    private string _mainTitleKey = "rep.sales";
    private string _rangeText = string.Empty;
    private readonly List<string> _filterParts = new();
    private readonly List<UiOption> _categoryOptions = new();
    private List<ReportColumn> _columns = new();
    private List<ReportRow> _rows = new();
    private ReportRow? _totals;
    private List<SummaryChip> _summary = new();
    private ReportDocument? _document;
    private DateOnly _from;
    private DateOnly _to;
    private bool _initializing;

    public ReportsView(AppSession session)
    {
        InitializeComponent();
        _session = session;
        _reports = new ReportRepository(session.Database);
        _expenses = new ExpenseRepository(session.Database);

        Localize();
        BuildPicker();
        LoadFilterOptions();
        ResetDates();
        ShowLanding();
    }

    private string T(string key) => _session.T(key);

    private void Localize()
    {
        Heading.Text = T("nav.reports");
        PrintButton.Content = T("common.print");
        PdfButton.Content = T("rep.exportPdf");
        ExcelButton.Content = T("rep.exportExcel");
        CsvButton.Content = T("rep.exportCsv");
        TodayButton.Content = T("common.today");
        YesterdayButton.Content = T("common.yesterday");
        WeekButton.Content = T("common.thisWeek");
        MonthButton.Content = T("common.thisMonth");
        RunButton.Content = T("rep.run");
        FromLabel.Text = T("common.from");
        ToLabel.Text = T("common.to");
        ChannelLabel.Text = T("rep.channel");
        CategoryLabel.Text = T("common.category");
        MethodLabel.Text = T("common.paymentMethod");
        SearchLabel.Text = T("common.search");
        ResultsLabel.Text = T("rep.results");
        LandingHint.Text = T("rep.landingHint");
        FilterSummary.Text = string.Empty;
        CostingText.Visibility = Visibility.Collapsed;
    }

    private void BuildPicker()
    {
        foreach (var (tag, key) in ReportCatalog)
        {
            var button = new Button
            {
                Content = T(key),
                Tag = tag,
                Style = (Style)FindResource("SecondaryButton"),
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(14, 7, 14, 7)
            };
            button.Click += OnPickReport;
            ReportPicker.Children.Add(button);
        }
    }

    private void LoadFilterOptions()
    {
        ChannelCombo.ItemsSource = new List<UiOption>
        {
            new() { Text = T("rep.allChannels"), Value = null },
            new() { Text = T("rep.retail"), Value = false },
            new() { Text = T("rep.wholesale"), Value = true }
        };
        ChannelCombo.SelectedIndex = 0;

        _categoryOptions.Add(new UiOption { Text = T("rep.allCategories"), Value = null });
        try
        {
            foreach (var category in _expenses.Categories())
            {
                _categoryOptions.Add(new UiOption { Text = category.Name, Value = category.Id });
            }
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Reports", ex.ToString());
        }

        CategoryCombo.ItemsSource = _categoryOptions;
        CategoryCombo.SelectedIndex = 0;

        MethodCombo.ItemsSource = new List<UiOption>
        {
            new() { Text = T("rep.allMethods"), Value = null },
            new() { Text = T("common.cash"), Value = CollectionMode.Cash },
            new() { Text = T("common.upi"), Value = CollectionMode.Upi },
            new() { Text = T("common.bankTransfer"), Value = CollectionMode.BankTransfer },
            new() { Text = T("common.card"), Value = CollectionMode.Card }
        };
        MethodCombo.SelectedIndex = 0;
    }

    private void ResetDates()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        _initializing = true;
        FromDate.SelectedDate = new DateOnly(today.Year, today.Month, 1).ToDateTime(TimeOnly.MinValue);
        ToDate.SelectedDate = today.ToDateTime(TimeOnly.MinValue);
        _initializing = false;
    }

    private void ShowLanding()
    {
        LandingHint.Visibility = Visibility.Visible;
        ReportHeaderPanel.Visibility = Visibility.Collapsed;
        FilterCard.Visibility = Visibility.Collapsed;
        SummaryItems.Visibility = Visibility.Collapsed;
        FilterSummary.Visibility = Visibility.Collapsed;
        CostingText.Visibility = Visibility.Collapsed;
        ResultsGrid.Visibility = Visibility.Collapsed;
        NoRowsText.Visibility = Visibility.Collapsed;
        ErrorText.Visibility = Visibility.Collapsed;
        RowCountText.Text = string.Empty;
    }

    private void OnPickReport(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        var changed = _report != tag;
        _report = tag;
        var catalogEntry = ReportCatalog.First(entry => entry.Tag == tag);
        SelectedTitle.Text = T(catalogEntry.Key);
        SelectedDesc.Text = T(catalogEntry.Key + "Desc");

        LandingHint.Visibility = Visibility.Collapsed;
        ReportHeaderPanel.Visibility = Visibility.Visible;
        FilterCard.Visibility = Visibility.Visible;
        SummaryItems.Visibility = Visibility.Visible;
        FilterSummary.Visibility = Visibility.Visible;

        ChannelPanel.Visibility = tag == "sales" ? Visibility.Visible : Visibility.Collapsed;
        CategoryPanel.Visibility = tag == "expenses" ? Visibility.Visible : Visibility.Collapsed;
        MethodPanel.Visibility = tag == "expenses" ? Visibility.Visible : Visibility.Collapsed;
        SearchPanel.Visibility = tag is "products" or "customers" or "purchases" or "suppliers"
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (changed)
        {
            SearchBox.Text = string.Empty;
        }

        RunReport();
    }

    private void OnToday(object sender, RoutedEventArgs e)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        SetRange(today, today);
    }

    private void OnYesterday(object sender, RoutedEventArgs e)
    {
        var yesterday = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
        SetRange(yesterday, yesterday);
    }

    private void OnThisWeek(object sender, RoutedEventArgs e)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var offset = ((int)today.DayOfWeek + 6) % 7;
        SetRange(today.AddDays(-offset), today);
    }

    private void OnThisMonth(object sender, RoutedEventArgs e)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        SetRange(new DateOnly(today.Year, today.Month, 1), today);
    }

    private void SetRange(DateOnly from, DateOnly to)
    {
        _initializing = true;
        FromDate.SelectedDate = from.ToDateTime(TimeOnly.MinValue);
        ToDate.SelectedDate = to.ToDateTime(TimeOnly.MinValue);
        _initializing = false;
        RunReport();
    }

    private void OnRun(object sender, RoutedEventArgs e)
    {
        RunReport();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            RunReport();
        }
    }

    private void RunReport()
    {
        if (_report is null || _initializing)
        {
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = DateOnly.FromDateTime(FromDate.SelectedDate ?? today.ToDateTime(TimeOnly.MinValue));
        var to = DateOnly.FromDateTime(ToDate.SelectedDate ?? today.ToDateTime(TimeOnly.MinValue));
        if (from > to)
        {
            ShowReportError(T("rep.invalidRange"));
            return;
        }

        _from = from;
        _to = to;
        _rangeText = string.Empty;
        _columns = new List<ReportColumn>();
        _rows = new List<ReportRow>();
        _totals = null;
        _summary = new List<SummaryChip>();
        _filterParts.Clear();
        _filterParts.Add($"{T("rep.range")}: {from:dd MMM yyyy} – {to:dd MMM yyyy}");
        CostingText.Visibility = Visibility.Collapsed;

        try
        {
            switch (_report)
            {
                case "sales":
                    BuildSales(from, to);
                    break;
                case "products":
                    BuildProducts(from, to);
                    break;
                case "customers":
                    BuildCustomers(from, to);
                    break;
                case "udhaar":
                    BuildUdhaar(to);
                    break;
                case "purchases":
                    BuildPurchases(from, to);
                    break;
                case "suppliers":
                    BuildSuppliers(from, to);
                    break;
                case "expenses":
                    BuildExpenses(from, to);
                    break;
                case "stock":
                    BuildStock(to);
                    break;
                case "profit":
                    BuildProfit(from, to);
                    break;
                case "returns":
                    BuildReturns(from, to);
                    break;
                default:
                    return;
            }

            _document = BuildDocument();
            Render();
        }
        catch (Exception ex)
        {
            _session.Logger.Error("Reports", ex.ToString());
            ShowReportError(T("common.loadFailed"));
        }
    }

    private void BuildSales(DateOnly from, DateOnly to)
    {
        _mainTitleKey = "rep.sales";
        var report = _reports.Sales(from, to);
        IEnumerable<SalesInvoiceRow> invoices = report.Invoices;
        var wholesale = (ChannelCombo.SelectedItem as UiOption)?.Value as bool?;
        if (wholesale is bool channel)
        {
            invoices = invoices.Where(i => i.IsWholesale == channel);
            _filterParts.Add($"{T("rep.channel")}: {(channel ? T("rep.wholesale") : T("rep.retail"))}");
        }

        var rows = invoices.ToList();
        var gross = rows.Sum(r => r.GrossPaise);
        var discount = rows.Sum(r => r.DiscountPaise);
        var taxable = rows.Sum(r => r.TaxablePaise);
        var gst = rows.Sum(r => r.GstPaise);
        var net = rows.Sum(r => r.NetPaise);
        var paid = rows.Sum(r => r.PaidPaise);
        var balance = rows.Sum(r => r.BalancePaise);

        _summary.Add(new SummaryChip { Label = T("rep.sum.invoices"), Value = rows.Count.ToString(CultureInfo.CurrentCulture) });
        AddMoneySummary("rep.sum.gross", gross);
        AddMoneySummary("rep.sum.discount", discount);
        AddMoneySummary("rep.sum.taxable", taxable);
        AddMoneySummary("rep.sum.gst", gst);
        AddMoneySummary("rep.sum.net", net);
        AddMoneySummary("rep.sum.paid", paid);
        AddMoneySummary("rep.sum.outstanding", balance);

        AddColumn("rep.col.date");
        AddColumn("rep.col.invoice");
        AddColumn("rep.col.customer");
        AddColumn("rep.col.channel");
        AddColumn("rep.col.net", ReportColumnFormat.Money);
        AddColumn("rep.col.paid", ReportColumnFormat.Money);
        AddColumn("rep.col.balance", ReportColumnFormat.Money);

        foreach (var row in rows.OrderBy(r => r.Date).ThenBy(r => r.InvoiceId))
        {
            _rows.Add(ReportRow.Of(
                ReportCell.FromText(DateText(row.Date)),
                ReportCell.FromText(row.Number),
                ReportCell.FromText(row.CustomerName),
                ReportCell.FromText(row.IsWholesale ? T("rep.wholesale") : T("rep.retail")),
                MoneyCell(row.NetPaise),
                MoneyCell(row.PaidPaise),
                MoneyCell(row.BalancePaise)));
        }

        _totals = ReportRow.Of(
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.FromText(T("common.total")),
            ReportCell.Empty,
            MoneyCell(net),
            MoneyCell(paid),
            MoneyCell(balance));
    }

    private void BuildProducts(DateOnly from, DateOnly to)
    {
        _mainTitleKey = "rep.products";
        var report = _reports.Products(from, to);
        var rows = report.Rows.AsEnumerable();
        var search = SearchBox.Text.Trim();
        if (search.Length > 0)
        {
            rows = rows.Where(r => r.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
            _filterParts.Add($"{T("rep.searchRows")}: {search}");
        }

        var list = rows.ToList();
        var salesValue = list.Sum(r => r.SalesValuePaise);
        var cost = list.Sum(r => r.CostPaise);
        var profit = list.Sum(r => r.ProfitPaise);

        _summary.Add(new SummaryChip { Label = T("rep.sum.products"), Value = list.Count.ToString(CultureInfo.CurrentCulture) });
        AddMoneySummary("rep.sum.sales", salesValue);
        AddMoneySummary("rep.col.cost", cost);
        AddMoneySummary("rep.col.profit", profit);

        AddColumn("rep.col.product");
        AddColumn("rep.col.unit");
        AddColumn("rep.col.qty", ReportColumnFormat.Number);
        AddColumn("rep.col.salesValue", ReportColumnFormat.Money);
        AddColumn("rep.col.cost", ReportColumnFormat.Money);
        AddColumn("rep.col.profit", ReportColumnFormat.Money);

        foreach (var row in list)
        {
            _rows.Add(ReportRow.Of(
                ReportCell.FromText(row.Name),
                ReportCell.FromText(row.Unit),
                NumberCell(row.Quantity),
                MoneyCell(row.SalesValuePaise),
                MoneyCell(row.CostPaise),
                MoneyCell(row.ProfitPaise)));
        }

        _totals = ReportRow.Of(
            ReportCell.FromText(T("common.total")),
            ReportCell.Empty,
            NumberCell(list.Sum(r => r.Quantity)),
            MoneyCell(salesValue),
            MoneyCell(cost),
            MoneyCell(profit));

        ShowCostingNote(T("rep.costingNote"));
    }

    private void BuildCustomers(DateOnly from, DateOnly to)
    {
        _mainTitleKey = "rep.customers";
        var report = _reports.Customers(from, to, to);
        var rows = report.Rows.AsEnumerable();
        var search = SearchBox.Text.Trim();
        if (search.Length > 0)
        {
            rows = rows.Where(r => r.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
            _filterParts.Add($"{T("rep.searchRows")}: {search}");
        }

        var list = rows.ToList();
        AddMoneySummary("rep.sum.sales", list.Sum(r => r.SalesPaise));
        AddMoneySummary("rep.sum.received", list.Sum(r => r.ReceivedPaise));
        AddMoneySummary("rep.sum.outstanding", list.Sum(r => r.OutstandingPaise));
        AddMoneySummary("rep.sum.overdue", list.Sum(r => r.OverduePaise));

        AddColumn("rep.col.customer");
        AddColumn("rep.col.sales", ReportColumnFormat.Money);
        AddColumn("rep.col.received", ReportColumnFormat.Money);
        AddColumn("rep.col.outstanding", ReportColumnFormat.Money);
        AddColumn("rep.col.overdue", ReportColumnFormat.Money);
        AddColumn("rep.col.daysOverdue", ReportColumnFormat.Number);

        foreach (var row in list)
        {
            _rows.Add(ReportRow.Of(
                ReportCell.FromText(row.Name),
                MoneyCell(row.SalesPaise),
                MoneyCell(row.ReceivedPaise),
                MoneyCell(row.OutstandingPaise),
                MoneyCell(row.OverduePaise),
                NumberCell(row.OverdueDays)));
        }

        _totals = ReportRow.Of(
            ReportCell.FromText(T("common.total")),
            MoneyCell(list.Sum(r => r.SalesPaise)),
            MoneyCell(list.Sum(r => r.ReceivedPaise)),
            MoneyCell(list.Sum(r => r.OutstandingPaise)),
            MoneyCell(list.Sum(r => r.OverduePaise)),
            ReportCell.Empty);
    }

    private void BuildUdhaar(DateOnly asOf)
    {
        _mainTitleKey = "rep.udhaar";
        var report = _reports.Udhaar(asOf);
        _rangeText = $"{T("rep.asOf")} {asOf:dd MMM yyyy}";
        _filterParts.Clear();
        _filterParts.Add($"{T("rep.asOf")}: {asOf:dd MMM yyyy}");

        AddMoneySummary("rep.sum.outstanding", report.TotalOutstandingPaise);
        for (var i = 0; i < report.Buckets.Count && i < 4; i++)
        {
            var bucket = report.Buckets[i];
            _summary.Add(new SummaryChip
            {
                Label = T($"rep.bucket.{i + 1}"),
                Value = $"{Amount.Format(bucket.AmountPaise)} · {bucket.InvoiceCount}"
            });
        }

        AddColumn("rep.col.date");
        AddColumn("rep.col.invoice");
        AddColumn("rep.col.customer");
        AddColumn("rep.col.dueDate");
        AddColumn("rep.col.daysOverdue", ReportColumnFormat.Number);
        AddColumn("rep.col.balance", ReportColumnFormat.Money);

        foreach (var row in report.Invoices.OrderByDescending(r => r.DaysOverdue).ThenBy(r => r.InvoiceDate))
        {
            _rows.Add(ReportRow.Of(
                ReportCell.FromText(DateText(row.InvoiceDate)),
                ReportCell.FromText(row.Number),
                ReportCell.FromText(row.CustomerName),
                ReportCell.FromText(row.DueDate is { } due ? DateText(due) : T("common.notAvailable")),
                NumberCell(row.DaysOverdue),
                MoneyCell(row.BalancePaise)));
        }

        _totals = ReportRow.Of(
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.FromText(T("common.total")),
            ReportCell.Empty,
            ReportCell.Empty,
            MoneyCell(report.TotalOutstandingPaise));
    }

    private void BuildPurchases(DateOnly from, DateOnly to)
    {
        _mainTitleKey = "rep.purchases";
        var report = _reports.Purchases(from, to);
        var rows = report.Purchases.AsEnumerable();
        var search = SearchBox.Text.Trim();
        if (search.Length > 0)
        {
            rows = rows.Where(r => r.SupplierName.Contains(search, StringComparison.OrdinalIgnoreCase));
            _filterParts.Add($"{T("rep.searchRows")}: {search}");
        }

        var list = rows.ToList();
        var net = list.Sum(r => r.NetPaise);
        var gst = list.Sum(r => r.InputGstPaise);
        var paid = list.Sum(r => r.PaidPaise);
        var balance = list.Sum(r => r.BalancePaise);

        _summary.Add(new SummaryChip { Label = T("rep.sum.invoices"), Value = list.Count.ToString(CultureInfo.CurrentCulture) });
        AddMoneySummary("rep.sum.net", net);
        AddMoneySummary("rep.sum.gst", gst);
        AddMoneySummary("rep.sum.paid", paid);
        AddMoneySummary("rep.sum.outstanding", balance);

        AddColumn("rep.col.date");
        AddColumn("rep.col.invoice");
        AddColumn("rep.col.supplier");
        AddColumn("rep.col.net", ReportColumnFormat.Money);
        AddColumn("rep.col.paid", ReportColumnFormat.Money);
        AddColumn("rep.col.balance", ReportColumnFormat.Money);

        foreach (var row in list.OrderBy(r => r.Date).ThenBy(r => r.PurchaseId))
        {
            _rows.Add(ReportRow.Of(
                ReportCell.FromText(DateText(row.Date)),
                ReportCell.FromText(row.SupplierInvoiceNumber.Length == 0 ? row.Number : row.SupplierInvoiceNumber),
                ReportCell.FromText(row.SupplierName),
                MoneyCell(row.NetPaise),
                MoneyCell(row.PaidPaise),
                MoneyCell(row.BalancePaise)));
        }

        _totals = ReportRow.Of(
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.FromText(T("common.total")),
            MoneyCell(net),
            MoneyCell(paid),
            MoneyCell(balance));
    }

    private void BuildReturns(DateOnly from, DateOnly to)
    {
        _mainTitleKey = "rep.returns";
        var report = _reports.Returns(from, to);
        var rows = report.Rows.AsEnumerable();
        var search = SearchBox.Text.Trim();
        if (search.Length > 0)
        {
            rows = rows.Where(row =>
                row.CustomerName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.ProductName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Number.Contains(search, StringComparison.OrdinalIgnoreCase));
            _filterParts.Add($"{T("rep.searchRows")}: {search}");
        }

        var list = rows.ToList();
        _summary.Add(new SummaryChip { Label = T("rep.sum.count"), Value = report.ReturnCount.ToString(CultureInfo.CurrentCulture) });
        AddMoneySummary("rep.sum.credit", report.TotalCreditPaise);
        AddMoneySummary("rep.sum.refund", report.CashRefundPaise);
        AddMoneySummary("rep.sum.udhaarAdjusted", report.UdhaarAdjustedPaise);

        AddColumn("rep.col.date");
        AddColumn("rep.col.creditNote");
        AddColumn("rep.col.invoice");
        AddColumn("rep.col.customer");
        AddColumn("rep.col.product");
        AddColumn("rep.col.batch");
        AddColumn("rep.col.qty");
        AddColumn("rep.col.condition");
        AddColumn("rep.col.settlement");
        AddColumn("rep.col.reason");
        AddColumn("rep.col.credit", ReportColumnFormat.Money);
        AddColumn("rep.col.refund", ReportColumnFormat.Money);

        foreach (var row in list)
        {
            _rows.Add(ReportRow.Of(
                ReportCell.FromText(DateText(row.Date)),
                ReportCell.FromText(row.Number),
                ReportCell.FromText(row.InvoiceNumber),
                ReportCell.FromText(row.CustomerName),
                ReportCell.FromText(row.ProductName),
                ReportCell.FromText(row.BatchNumber),
                ReportCell.FromText(row.Quantity.ToString("0.###", CultureInfo.InvariantCulture)),
                ReportCell.FromText(T(row.Condition switch
                {
                    2 => "return.condition.damaged",
                    3 => "return.condition.expired",
                    _ => "return.condition.good"
                })),
                ReportCell.FromText(T(row.Settlement == 2 ? "return.settlement.cash" : "return.settlement.udhaar")),
                ReportCell.FromText(row.Reason),
                MoneyCell(row.CreditPaise),
                MoneyCell(row.RefundPaise)));
        }

        _totals = ReportRow.Of(
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.FromText(T("common.total")),
            MoneyCell(report.TotalCreditPaise),
            MoneyCell(report.CashRefundPaise));
    }

    private void BuildSuppliers(DateOnly from, DateOnly to)
    {
        _mainTitleKey = "rep.suppliers";
        var report = _reports.Suppliers(from, to);
        var rows = report.Rows.AsEnumerable();
        var search = SearchBox.Text.Trim();
        if (search.Length > 0)
        {
            rows = rows.Where(r => r.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
            _filterParts.Add($"{T("rep.searchRows")}: {search}");
        }

        var list = rows.ToList();
        _summary.Add(new SummaryChip { Label = T("rep.sum.suppliers"), Value = list.Count.ToString(CultureInfo.CurrentCulture) });
        AddMoneySummary("rep.sum.purchases", list.Sum(r => r.PurchasesPaise));
        AddMoneySummary("rep.sum.paid", list.Sum(r => r.PaidPaise));
        AddMoneySummary("rep.sum.outstanding", list.Sum(r => r.OutstandingPaise));

        AddColumn("rep.col.supplier");
        AddColumn("rep.col.invoices", ReportColumnFormat.Number);
        AddColumn("rep.col.purchases", ReportColumnFormat.Money);
        AddColumn("rep.col.paid", ReportColumnFormat.Money);
        AddColumn("rep.col.outstanding", ReportColumnFormat.Money);

        foreach (var row in list)
        {
            _rows.Add(ReportRow.Of(
                ReportCell.FromText(row.Name),
                NumberCell(row.PurchaseCount),
                MoneyCell(row.PurchasesPaise),
                MoneyCell(row.PaidPaise),
                MoneyCell(row.OutstandingPaise)));
        }

        _totals = ReportRow.Of(
            ReportCell.FromText(T("common.total")),
            NumberCell(list.Sum(r => r.PurchaseCount)),
            MoneyCell(list.Sum(r => r.PurchasesPaise)),
            MoneyCell(list.Sum(r => r.PaidPaise)),
            MoneyCell(list.Sum(r => r.OutstandingPaise)));
    }

    private void BuildExpenses(DateOnly from, DateOnly to)
    {
        _mainTitleKey = "rep.expenses";
        var category = (CategoryCombo.SelectedItem as UiOption)?.Value as long?;
        var method = (MethodCombo.SelectedItem as UiOption)?.Value as CollectionMode?;

        var report = _reports.Expenses(from, to, category, method);

        if (category is not null)
        {
            _filterParts.Add($"{T("common.category")}: {(CategoryCombo.SelectedItem as UiOption)?.Text}");
        }

        if (method is not null)
        {
            _filterParts.Add($"{T("common.paymentMethod")}: {(MethodCombo.SelectedItem as UiOption)?.Text}");
        }

        AddMoneySummary("rep.sum.business", report.BusinessTotalPaise);
        AddMoneySummary("rep.sum.personal", report.PersonalWithdrawalPaise);
        AddMoneySummary("exp.totalOutflow", report.TotalOutflowPaise);

        AddColumn("rep.col.date");
        AddColumn("rep.col.category");
        AddColumn("rep.col.description");
        AddColumn("rep.col.amount", ReportColumnFormat.Money);
        AddColumn("rep.col.method");

        foreach (var expense in report.Expenses.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id))
        {
            _rows.Add(ReportRow.Of(
                ReportCell.FromText(DateText(expense.Date)),
                ReportCell.FromText(expense.CategoryName),
                ReportCell.FromText(expense.Description),
                MoneyCell(expense.AmountPaise),
                ReportCell.FromText(MethodText(expense.PaymentMethod))));
        }

        _totals = ReportRow.Of(
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.FromText(T("common.total")),
            MoneyCell(report.TotalOutflowPaise),
            ReportCell.Empty);
    }

    private void BuildStock(DateOnly asOf)
    {
        _mainTitleKey = "rep.stock";
        var report = _reports.Stock(asOf);
        _rangeText = $"{T("rep.asOf")} {asOf:dd MMM yyyy}";
        _filterParts.Clear();
        _filterParts.Add($"{T("rep.asOf")}: {asOf:dd MMM yyyy}");

        _summary.Add(new SummaryChip { Label = T("rep.sum.products"), Value = report.ProductCount.ToString(CultureInfo.CurrentCulture) });
        AddMoneySummary("rep.sum.stockValue", report.TotalValuationPaise);
        _summary.Add(new SummaryChip { Label = T("rep.col.lowStock"), Value = report.LowStock.Count.ToString(CultureInfo.CurrentCulture) });
        _summary.Add(new SummaryChip { Label = T("rep.col.nearExpiry"), Value = report.NearExpiry.Count.ToString(CultureInfo.CurrentCulture) });

        AddColumn("rep.col.product");
        AddColumn("rep.col.unit");
        AddColumn("rep.col.qty", ReportColumnFormat.Number);
        AddColumn("rep.col.stockValue", ReportColumnFormat.Money);
        AddColumn("rep.col.lowStock");
        AddColumn("rep.col.nearExpiry", ReportColumnFormat.Number);
        AddColumn("rep.col.expired", ReportColumnFormat.Number);

        foreach (var row in report.Rows)
        {
            _rows.Add(ReportRow.Of(
                ReportCell.FromText(row.Name),
                ReportCell.FromText(row.Unit),
                NumberCell(row.Quantity),
                MoneyCell(row.ValuationPaise),
                ReportCell.FromText(row.IsLowStock ? "✓" : T("common.notAvailable")),
                NumberCell(row.NearExpiryQuantity),
                NumberCell(row.ExpiredQuantity)));
        }

        _totals = ReportRow.Of(
            ReportCell.FromText(T("common.total")),
            ReportCell.Empty,
            NumberCell(report.Rows.Sum(r => r.Quantity)),
            MoneyCell(report.TotalValuationPaise),
            ReportCell.Empty,
            ReportCell.Empty,
            ReportCell.Empty);

        ShowCostingNote(T("rep.costingNote"));
    }

    private void BuildProfit(DateOnly from, DateOnly to)
    {
        _mainTitleKey = "rep.profit";
        var report = _reports.Profit(from, to);

        AddMoneySummary("rep.sum.revenue", report.RevenuePaise);
        AddMoneySummary("rep.sum.cogs", report.CogsPaise);
        AddMoneySummary("rep.sum.grossProfit", report.GrossProfitPaise);
        AddMoneySummary("rep.sum.business", report.BusinessExpensePaise);
        AddMoneySummary("rep.sum.netProfit", report.NetProfitPaise);

        AddColumn("rep.col.metric");
        AddColumn("rep.col.value", ReportColumnFormat.Money);

        _rows.Add(ReportRow.Of(ReportCell.FromText(T("rep.sum.revenue")), MoneyCell(report.RevenuePaise)));
        _rows.Add(ReportRow.Of(ReportCell.FromText(T("rep.sum.cogs")), MoneyCell(report.CogsPaise)));
        _rows.Add(ReportRow.Of(ReportCell.FromText(T("rep.sum.grossProfit")), MoneyCell(report.GrossProfitPaise)));
        _rows.Add(ReportRow.Of(ReportCell.FromText(T("rep.sum.business")), MoneyCell(report.BusinessExpensePaise)));
        _rows.Add(ReportRow.Of(ReportCell.FromText(T("rep.sum.netProfit")), MoneyCell(report.NetProfitPaise)));

        ShowCostingNote($"{T("rep.costing")}: {report.CostingMethod}");
    }

    private ReportDocument BuildDocument()
    {
        var sections = new List<ReportSection>();
        if (_summary.Count > 0)
        {
            sections.Add(new ReportSection(
                T("rep.summary"),
                new[] { ReportColumn.Text(T("rep.col.metric")), ReportColumn.Text(T("rep.col.value")) },
                _summary.Select(chip => ReportRow.Of(
                    ReportCell.FromText(chip.Label),
                    ReportCell.FromText(chip.Value))).ToList()));
        }

        sections.Add(new ReportSection(T(_mainTitleKey), _columns, _rows, _totals));

        return new ReportDocument(
            T(_mainTitleKey),
            _session.Profile.ShopName,
            string.IsNullOrEmpty(_rangeText) ? $"{_from:dd MMM yyyy} – {_to:dd MMM yyyy}" : _rangeText,
            string.Join(" · ", _filterParts),
            sections);
    }

    private void Render()
    {
        ResultsGrid.Columns.Clear();
        for (var i = 0; i < _columns.Count; i++)
        {
            var column = _columns[i];
            var gridColumn = new DataGridTextColumn
            {
                Header = column.Header,
                Binding = new System.Windows.Data.Binding($"Cells[{i}]"),
                IsReadOnly = true
            };
            if (column.Alignment == ReportAlignment.Right)
            {
                gridColumn.ElementStyle = (Style)FindResource("ReportMoneyCell");
            }

            ResultsGrid.Columns.Add(gridColumn);
        }

        var displayRows = _rows.Select(row => new ReportRowView(row)).ToList();
        ResultsGrid.ItemsSource = displayRows;
        NoRowsText.Text = T("rep.noData");
        NoRowsText.Visibility = displayRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResultsGrid.Visibility = displayRows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RowCountText.Text = $"{displayRows.Count} {T("common.records")}";
        SummaryItems.ItemsSource = _summary;
        SummaryItems.Visibility = Visibility.Visible;
        FilterSummary.Text = string.Join(" · ", _filterParts);
        FilterSummary.Visibility = Visibility.Visible;
        ErrorText.Visibility = Visibility.Collapsed;

        var enabled = _document is not null;
        PrintButton.IsEnabled = enabled;
        PdfButton.IsEnabled = enabled;
        ExcelButton.IsEnabled = enabled;
        CsvButton.IsEnabled = enabled;
    }

    private void ShowReportError(string message)
    {
        ResultsGrid.Columns.Clear();
        ResultsGrid.ItemsSource = null;
        ResultsGrid.Visibility = Visibility.Collapsed;
        NoRowsText.Visibility = Visibility.Collapsed;
        SummaryItems.ItemsSource = null;
        SummaryItems.Visibility = Visibility.Collapsed;
        FilterSummary.Visibility = Visibility.Collapsed;
        CostingText.Visibility = Visibility.Collapsed;
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        RowCountText.Text = string.Empty;
        PrintButton.IsEnabled = false;
        PdfButton.IsEnabled = false;
        ExcelButton.IsEnabled = false;
        CsvButton.IsEnabled = false;
        _document = null;
    }

    private void ShowCostingNote(string text)
    {
        CostingText.Text = text;
        CostingText.Visibility = Visibility.Visible;
    }

    private void AddColumn(string headerKey, ReportColumnFormat format = ReportColumnFormat.Text)
    {
        _columns.Add(format switch
        {
            ReportColumnFormat.Money => ReportColumn.Money(T(headerKey)),
            ReportColumnFormat.Number => ReportColumn.Number(T(headerKey)),
            _ => ReportColumn.Text(T(headerKey))
        });
    }

    private void AddMoneySummary(string labelKey, long paise)
    {
        _summary.Add(new SummaryChip { Label = T(labelKey), Value = Amount.Format(paise) });
    }

    private static ReportCell MoneyCell(long paise) => ReportCell.FromMoney(paise, Amount.Format(paise));

    private static ReportCell NumberCell(decimal value) =>
        ReportCell.FromNumber(value, value.ToString("0.###", CultureInfo.CurrentCulture));

    private static string DateText(DateOnly date) => date.ToString("dd MMM yyyy", CultureInfo.CurrentCulture);

    private string MethodText(CollectionMode mode) => mode switch
    {
        CollectionMode.Cash => T("common.cash"),
        CollectionMode.Upi => T("common.upi"),
        CollectionMode.BankTransfer => T("common.bankTransfer"),
        CollectionMode.Card => T("common.card"),
        _ => mode.ToString()
    };

    private void OnPrint(object sender, RoutedEventArgs e)
    {
        if (_document is null)
        {
            return;
        }

        try
        {
            var dialog = new PrintDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            var flow = BuildFlowDocument(_document);
            flow.PageWidth = dialog.PrintableAreaWidth;
            flow.PageHeight = dialog.PrintableAreaHeight;
            flow.ColumnWidth = dialog.PrintableAreaWidth;
            flow.PagePadding = new Thickness(40);
            dialog.PrintDocument(((IDocumentPaginatorSource)flow).DocumentPaginator, _document.Title);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("ReportsPrint", ex.ToString());
            ShowMessage(T("common.printFailed"));
        }
    }

    private void OnExportPdf(object sender, RoutedEventArgs e) =>
        Export(".pdf", "PDF (*.pdf)|*.pdf", PdfExport.Write);

    private void OnExportExcel(object sender, RoutedEventArgs e) =>
        Export(".xls", "Excel (*.xls)|*.xls", ExcelExport.Write);

    private void OnExportCsv(object sender, RoutedEventArgs e) =>
        Export(".csv", "CSV (*.csv)|*.csv", CsvExport.Write);

    private void Export(string extension, string filter, Action<ReportDocument, Stream> write)
    {
        if (_document is null || _report is null)
        {
            return;
        }

        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = T("common.export"),
                Filter = filter,
                DefaultExt = extension,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = $"AgriMunim_{_report}_{_from:yyyyMMdd}_{_to:yyyyMMdd}{extension}"
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            {
                return;
            }

            using var stream = new FileStream(dialog.FileName, FileMode.Create, FileAccess.Write);
            write(_document, stream);
        }
        catch (Exception ex)
        {
            _session.Logger.Error("ReportsExport", ex.ToString());
            ShowMessage(T("common.exportFailed"));
        }
    }

    private void ShowMessage(string message)
    {
        MessageBox.Show(
            Window.GetWindow(this),
            message,
            T("common.error"),
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private FlowDocument BuildFlowDocument(ReportDocument document)
    {
        var flow = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 11,
            PagePadding = new Thickness(40),
            ColumnWidth = double.PositiveInfinity
        };

        flow.Blocks.Add(new Paragraph(new Run(document.Title))
        {
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 2)
        });

        if (document.BusinessName.Length > 0)
        {
            flow.Blocks.Add(new Paragraph(new Run(document.BusinessName))
            {
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 2)
            });
        }

        flow.Blocks.Add(new Paragraph(new Run(document.DateRange))
        {
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromRgb(80, 92, 84)),
            Margin = new Thickness(0, 0, 0, 2)
        });

        if (document.FilterDescription.Length > 0)
        {
            flow.Blocks.Add(new Paragraph(new Run(document.FilterDescription))
            {
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(110, 120, 113)),
                Margin = new Thickness(0, 0, 0, 10)
            });
        }

        foreach (var section in document.Sections)
        {
            flow.Blocks.Add(new Paragraph(new Run(section.Title))
            {
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 4)
            });
            flow.Blocks.Add(BuildTable(section));
        }

        flow.Blocks.Add(new Paragraph(new Run($"{T("common.generatedOn")} {DateTime.Now:dd MMM yyyy HH:mm}"))
        {
            FontSize = 9,
            Foreground = new SolidColorBrush(Color.FromRgb(130, 138, 132)),
            Margin = new Thickness(0, 14, 0, 0)
        });

        return flow;
    }

    private static Table BuildTable(ReportSection section)
    {
        var table = new Table
        {
            CellSpacing = 0,
            BorderBrush = new SolidColorBrush(Color.FromRgb(221, 229, 223)),
            BorderThickness = new Thickness(1)
        };

        foreach (var _ in section.Columns)
        {
            table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        }

        var group = new TableRowGroup();

        var header = new TableRow { Background = new SolidColorBrush(Color.FromRgb(240, 245, 241)) };
        for (var i = 0; i < section.Columns.Count; i++)
        {
            var column = section.Columns[i];
            header.Cells.Add(BuildCell(column.Header, column.Alignment, true, false));
        }

        group.Rows.Add(header);

        foreach (var row in section.Rows)
        {
            group.Rows.Add(BuildRow(row, section.Columns, false));
        }

        if (section.Totals is not null)
        {
            group.Rows.Add(BuildRow(section.Totals, section.Columns, true));
        }

        table.RowGroups.Add(group);
        return table;
    }

    private static TableRow BuildRow(ReportRow row, IReadOnlyList<ReportColumn> columns, bool bold)
    {
        var tableRow = new TableRow();
        for (var i = 0; i < columns.Count; i++)
        {
            var text = i < row.Cells.Count ? row.Cells[i].Text : string.Empty;
            tableRow.Cells.Add(BuildCell(text, columns[i].Alignment, bold, bold));
        }

        return tableRow;
    }

    private static TableCell BuildCell(string text, ReportAlignment alignment, bool bold, bool shaded)
    {
        var cell = new TableCell(new Paragraph(new Run(text))
        {
            Margin = new Thickness(0),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        })
        {
            Padding = new Thickness(6, 4, 6, 4),
            BorderBrush = new SolidColorBrush(Color.FromRgb(221, 229, 223)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            TextAlignment = alignment switch
            {
                ReportAlignment.Right => TextAlignment.Right,
                ReportAlignment.Center => TextAlignment.Center,
                _ => TextAlignment.Left
            }
        };

        if (shaded)
        {
            cell.Background = new SolidColorBrush(Color.FromRgb(247, 250, 248));
        }

        return cell;
    }
}

public sealed class SummaryChip
{
    public string Label { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
}

public sealed class ReportRowView
{
    public ReportRowView(ReportRow row)
    {
        Cells = row.Cells.Select(cell => cell.Text).ToArray();
    }

    public string[] Cells { get; }
}
