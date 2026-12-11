using System.Globalization;
using AgriMunim.Core.Domain;
using AgriMunim.Core.Reports;
using Microsoft.Data.Sqlite;

namespace AgriMunim.Data.Reports;

/// <summary>
/// Read-only projections over the operational ledgers. Every figure comes from the same invoice,
/// purchase, payment and expense rows the rest of the app writes; nothing is cached or duplicated.
/// </summary>
public sealed class ReportRepository
{
    private const string CostingMethod = "Latest purchase price";
    private const int NearExpiryDays = 30;

    private readonly AppDatabase _database;
    private readonly ExpenseRepository _expenses;

    public ReportRepository(AppDatabase database)
    {
        _database = database;
        _expenses = new ExpenseRepository(database);
    }

    // -----------------------------------------------------------------------
    // Sales
    // -----------------------------------------------------------------------

    public SalesReport Sales(DateOnly from, DateOnly to)
    {
        EnsureRange(from, to);

        using var connection = _database.Open();

        var invoices = new List<SalesInvoiceRow>();
        long gross = 0, discount = 0, taxable = 0, gst = 0, roundOff = 0, net = 0, paid = 0;

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT i.id, i.number, i.invoice_date, i.customer_name, COALESCE(c.category, ''),
                       i.sub_total_paise, i.discount_paise, i.taxable_paise,
                       i.cgst_paise + i.sgst_paise + i.igst_paise, i.round_off_paise,
                       i.grand_total_paise, i.paid_paise
                FROM invoice i
                LEFT JOIN customer c ON c.id = i.customer_id
                WHERE i.status = 0 AND i.invoice_date >= $from AND i.invoice_date <= $to
                ORDER BY i.invoice_date, i.id;
                """;
            command.Parameters.AddWithValue("$from", Text(from));
            command.Parameters.AddWithValue("$to", Text(to));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var row = new SalesInvoiceRow(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    Date(reader.GetString(2)),
                    reader.GetString(3),
                    IsWholesale(reader.GetString(4)),
                    reader.GetInt64(5),
                    reader.GetInt64(6),
                    reader.GetInt64(7),
                    reader.GetInt64(8),
                    reader.GetInt64(9),
                    reader.GetInt64(10),
                    reader.GetInt64(11),
                    reader.GetInt64(10) - reader.GetInt64(11));

                invoices.Add(row);
                gross += row.GrossPaise;
                discount += row.DiscountPaise;
                taxable += row.TaxablePaise;
                gst += row.GstPaise;
                roundOff += row.RoundOffPaise;
                net += row.NetPaise;
                paid += row.PaidPaise;
            }
        }

        var byDay = invoices
            .GroupBy(row => row.Date)
            .OrderBy(group => group.Key)
            .Select(group => new SalesDayRow(
                group.Key,
                group.Count(),
                group.Sum(row => row.GrossPaise),
                group.Sum(row => row.DiscountPaise),
                group.Sum(row => row.TaxablePaise),
                group.Sum(row => row.GstPaise),
                group.Sum(row => row.NetPaise)))
            .ToList();

        var byChannel = invoices
            .GroupBy(row => row.IsWholesale ? "Wholesale" : "Retail")
            .OrderBy(group => group.Key)
            .Select(group => new SalesChannelRow(group.Key, group.Count(), group.Sum(row => row.NetPaise)))
            .ToList();

        var byMethod = new List<SalesMethodRow>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT p.mode, SUM(pa.amount_paise), COUNT(DISTINCT p.id)
                FROM payment p
                JOIN payment_allocation pa ON pa.payment_id = p.id
                JOIN invoice i ON i.id = pa.invoice_id
                WHERE i.status = 0 AND i.invoice_date >= $from AND i.invoice_date <= $to
                GROUP BY p.mode
                ORDER BY p.mode;
                """;
            command.Parameters.AddWithValue("$from", Text(from));
            command.Parameters.AddWithValue("$to", Text(to));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                byMethod.Add(new SalesMethodRow((CollectionMode)reader.GetInt32(0), reader.GetInt64(1), reader.GetInt32(2)));
            }
        }

        return new SalesReport(
            from, to, invoices.Count, gross, discount, taxable, gst, roundOff, net, paid, net - paid,
            byDay, byMethod, byChannel, invoices);
    }

    public SalesReturnReport Returns(DateOnly from, DateOnly to)
    {
        EnsureRange(from, to);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.number, l.invoice_line_id, r.return_date, i.number,
                   COALESCE(NULLIF(i.customer_name, ''), 'Walk-in customer'),
                   l.product_name, l.batch_number, l.quantity, l.condition, r.settlement,
                   r.reason, l.total_paise, r.refund_paise
            FROM sale_return r
            JOIN sale_return_line l ON l.return_id = r.id
            JOIN invoice i ON i.id = r.invoice_id
            WHERE r.return_date >= $from AND r.return_date <= $to
            ORDER BY r.return_date, r.id, l.id;
            """;
        command.Parameters.AddWithValue("$from", Text(from));
        command.Parameters.AddWithValue("$to", Text(to));

        var rows = new List<SalesReturnReportRow>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new SalesReturnReportRow(
                reader.GetString(0),
                Date(reader.GetString(2)),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                decimal.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                reader.GetInt32(8),
                reader.GetInt32(9),
                reader.GetString(10),
                reader.GetInt64(11),
                reader.GetInt64(12)));
        }

        var credits = rows.Sum(row => row.CreditPaise);
        var cash = rows.Sum(row => row.RefundPaise);
        var returns = rows.Select(row => row.Number).Distinct().Count();
        return new SalesReturnReport(from, to, returns, credits, cash, credits - cash, rows);
    }

    // -----------------------------------------------------------------------
    // Products
    // -----------------------------------------------------------------------

    public ProductReport Products(DateOnly from, DateOnly to)
    {
        EnsureRange(from, to);

        using var connection = _database.Open();
        var latestPrices = LatestPurchasePrices(connection);
        var defaultPrices = ProductPurchasePrices(connection);
        var units = new Dictionary<long, (string Name, string Unit, decimal Quantity, long SalesValue)>();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT il.product_id, p.name, p.unit, il.quantity, il.taxable_paise
                FROM invoice_line il
                JOIN invoice i ON i.id = il.invoice_id
                JOIN product p ON p.id = il.product_id
                WHERE i.status = 0 AND i.invoice_date >= $from AND i.invoice_date <= $to;
                """;
            command.Parameters.AddWithValue("$from", Text(from));
            command.Parameters.AddWithValue("$to", Text(to));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                var quantity = Quantity(reader.GetString(3));
                var value = reader.GetInt64(4);
                if (units.TryGetValue(id, out var current))
                {
                    units[id] = (current.Name, current.Unit, current.Quantity + quantity, current.SalesValue + value);
                }
                else
                {
                    units[id] = (reader.GetString(1), UnitName(reader.GetInt32(2)), quantity, value);
                }
            }
        }

        var rows = units
            .OrderByDescending(pair => pair.Value.SalesValue)
            .ThenBy(pair => pair.Value.Name, StringComparer.OrdinalIgnoreCase)
            .Select(pair =>
            {
                var latest = latestPrices.TryGetValue(pair.Key, out var price)
                    ? price
                    : defaultPrices.GetValueOrDefault(pair.Key);
                var cost = Round(pair.Value.Quantity * latest);
                return new ProductReportRow(
                    pair.Key,
                    pair.Value.Name,
                    pair.Value.Unit,
                    pair.Value.Quantity,
                    pair.Value.SalesValue,
                    latest,
                    cost,
                    pair.Value.SalesValue - cost);
            })
            .ToList();

        return new ProductReport(
            from,
            to,
            rows.Sum(row => row.SalesValuePaise),
            rows.Sum(row => row.CostPaise),
            rows.Sum(row => row.ProfitPaise),
            rows);
    }

    // -----------------------------------------------------------------------
    // Customers and Udhaar
    // -----------------------------------------------------------------------

    public CustomerReport Customers(DateOnly from, DateOnly to, DateOnly asOf)
    {
        EnsureRange(from, to);

        using var connection = _database.Open();
        var names = CustomerNames(connection);
        var sales = new Dictionary<long, long>();
        var received = new Dictionary<long, long>();
        var outstanding = new Dictionary<long, long>();
        var overdue = new Dictionary<long, long>();
        var overdueDays = new Dictionary<long, int>();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT COALESCE(customer_id, 0), customer_name, SUM(grand_total_paise)
                FROM invoice
                WHERE status = 0 AND invoice_date >= $from AND invoice_date <= $to
                GROUP BY COALESCE(customer_id, 0), customer_name;
                """;
            command.Parameters.AddWithValue("$from", Text(from));
            command.Parameters.AddWithValue("$to", Text(to));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                Add(sales, id, reader.GetInt64(2));
                names.TryAdd(id, reader.GetString(1));
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT COALESCE(customer_id, 0), SUM(amount_paise)
                FROM payment
                WHERE payment_date >= $from AND payment_date <= $to
                GROUP BY COALESCE(customer_id, 0);
                """;
            command.Parameters.AddWithValue("$from", Text(from));
            command.Parameters.AddWithValue("$to", Text(to));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                Add(received, reader.GetInt64(0), reader.GetInt64(1));
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT COALESCE(customer_id, 0), invoice_date, due_date,
                       grand_total_paise - paid_paise
                FROM invoice
                WHERE status = 0 AND grand_total_paise > paid_paise
                  AND invoice_date <= $asOf;
                """;
            command.Parameters.AddWithValue("$asOf", Text(asOf));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                var balance = reader.GetInt64(3);
                Add(outstanding, id, balance);

                var due = reader.IsDBNull(2) ? Date(reader.GetString(1)) : Date(reader.GetString(2));
                var days = asOf.DayNumber - due.DayNumber;
                if (days > 0)
                {
                    Add(overdue, id, balance);
                    var current = overdueDays.GetValueOrDefault(id);
                    if (days > current)
                    {
                        overdueDays[id] = days;
                    }
                }
            }
        }

        var ids = sales.Keys
            .Concat(received.Keys)
            .Concat(outstanding.Keys)
            .Distinct()
            .OrderByDescending(id => outstanding.GetValueOrDefault(id))
            .ThenBy(id => names.GetValueOrDefault(id, "Walk-in"), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rows = ids.Select(id => new CustomerReportRow(
            id,
            names.GetValueOrDefault(id, "Walk-in"),
            sales.GetValueOrDefault(id),
            received.GetValueOrDefault(id),
            outstanding.GetValueOrDefault(id),
            overdue.GetValueOrDefault(id),
            overdueDays.GetValueOrDefault(id))).ToList();

        return new CustomerReport(
            from,
            to,
            asOf,
            rows.Sum(row => row.SalesPaise),
            rows.Sum(row => row.ReceivedPaise),
            rows.Sum(row => row.OutstandingPaise),
            rows.Sum(row => row.OverduePaise),
            rows);
    }

    public UdhaarReport Udhaar(DateOnly asOf)
    {
        using var connection = _database.Open();
        var invoices = new List<UdhaarInvoiceRow>();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT id, number, customer_name, invoice_date, due_date,
                       grand_total_paise - paid_paise
                FROM invoice
                WHERE status = 0 AND grand_total_paise > paid_paise
                  AND invoice_date <= $asOf
                ORDER BY invoice_date, id;
                """;
            command.Parameters.AddWithValue("$asOf", Text(asOf));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var invoiceDate = Date(reader.GetString(3));
                DateOnly? due = reader.IsDBNull(4) ? null : Date(reader.GetString(4));
                var days = Math.Max(0, asOf.DayNumber - (due ?? invoiceDate).DayNumber);
                invoices.Add(new UdhaarInvoiceRow(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    invoiceDate,
                    due,
                    days,
                    reader.GetInt64(5)));
            }
        }

        var buckets = new[]
        {
            (Label: "0-15", Min: 0, Max: 15),
            (Label: "16-30", Min: 16, Max: 30),
            (Label: "31-60", Min: 31, Max: 60),
            (Label: "60+", Min: 61, Max: int.MaxValue)
        }.Select(bucket =>
        {
            var rows = invoices.Where(row => row.DaysOverdue >= bucket.Min && row.DaysOverdue <= bucket.Max).ToList();
            return new UdhaarBucketRow(
                bucket.Label,
                bucket.Min,
                bucket.Max,
                rows.Sum(row => row.BalancePaise),
                rows.Count,
                rows.Select(row => row.CustomerName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }).ToList();

        return new UdhaarReport(asOf, invoices.Sum(row => row.BalancePaise), buckets, invoices);
    }

    // -----------------------------------------------------------------------
    // Purchases and suppliers
    // -----------------------------------------------------------------------

    public PurchaseReport Purchases(DateOnly from, DateOnly to)
    {
        EnsureRange(from, to);

        using var connection = _database.Open();
        var purchases = new List<PurchaseInvoiceRow>();
        var purchaseSupplierIds = new Dictionary<long, long>();
        long gross = 0, taxable = 0, gst = 0, net = 0, paid = 0;

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT id, number, supplier_invoice_number, invoice_date, supplier_name,
                       sub_total_paise, taxable_paise, tax_paise, round_off_paise,
                       grand_total_paise, paid_paise, supplier_id, credited_paise
                FROM purchase
                WHERE status = 0 AND invoice_date >= $from AND invoice_date <= $to
                ORDER BY invoice_date, id;
                """;
            command.Parameters.AddWithValue("$from", Text(from));
            command.Parameters.AddWithValue("$to", Text(to));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var row = new PurchaseInvoiceRow(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    Date(reader.GetString(3)),
                    reader.GetString(4),
                    reader.GetInt64(5),
                    0,
                    reader.GetInt64(6),
                    reader.GetInt64(7),
                    reader.GetInt64(9),
                    reader.GetInt64(10),
                    reader.GetInt64(9) - reader.GetInt64(10) - reader.GetInt64(12));

                purchases.Add(row);
                purchaseSupplierIds[row.PurchaseId] = reader.GetInt64(11);
                gross += row.GrossPaise;
                taxable += row.TaxablePaise;
                gst += row.InputGstPaise;
                net += row.NetPaise;
                paid += row.PaidPaise;
            }
        }

        var byDay = purchases
            .GroupBy(row => row.Date)
            .OrderBy(group => group.Key)
            .Select(group => new PurchaseDayRow(
                group.Key,
                group.Count(),
                group.Sum(row => row.NetPaise),
                group.Sum(row => row.InputGstPaise)))
            .ToList();

        var supplierNames = SupplierNames(connection);
        var bySupplier = purchases
            .GroupBy(row => purchaseSupplierIds[row.PurchaseId])
            .Select(group =>
            {
                var id = group.Key;
                return new PurchaseSupplierRow(
                    id,
                    supplierNames.GetValueOrDefault(id, "Supplier"),
                    group.Count(),
                    group.Sum(row => row.NetPaise),
                    group.Sum(row => row.PaidPaise),
                    group.Sum(row => row.BalancePaise));
            })
            .OrderByDescending(row => row.NetPaise)
            .ToList();

        return new PurchaseReport(
            from, to, purchases.Count, gross, 0, taxable, gst, net, paid,
            purchases.Sum(row => row.BalancePaise),
            byDay, bySupplier, purchases);
    }

    public SupplierReport Suppliers(DateOnly from, DateOnly to)
    {
        EnsureRange(from, to);

        using var connection = _database.Open();
        var names = SupplierNames(connection);
        var purchases = new Dictionary<long, (int Count, long Net)>();
        var paid = new Dictionary<long, long>();
        var outstanding = new Dictionary<long, long>();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT supplier_id, COUNT(*), SUM(grand_total_paise)
                FROM purchase
                WHERE status = 0 AND invoice_date >= $from AND invoice_date <= $to
                GROUP BY supplier_id;
                """;
            command.Parameters.AddWithValue("$from", Text(from));
            command.Parameters.AddWithValue("$to", Text(to));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                purchases[reader.GetInt64(0)] = (reader.GetInt32(1), reader.GetInt64(2));
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT supplier_id, SUM(amount_paise)
                FROM supplier_payment
                WHERE payment_date >= $from AND payment_date <= $to
                GROUP BY supplier_id;
                """;
            command.Parameters.AddWithValue("$from", Text(from));
            command.Parameters.AddWithValue("$to", Text(to));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                paid[reader.GetInt64(0)] = reader.GetInt64(1);
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT supplier_id, SUM(grand_total_paise - paid_paise - credited_paise)
                FROM purchase
                WHERE status = 0 AND invoice_date <= $to
                GROUP BY supplier_id;
                """;
            command.Parameters.AddWithValue("$to", Text(to));

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                outstanding[reader.GetInt64(0)] = reader.GetInt64(1);
            }
        }

        var ids = purchases.Keys.Concat(paid.Keys).Concat(outstanding.Keys).Distinct()
            .OrderByDescending(id => outstanding.GetValueOrDefault(id))
            .ThenBy(id => names.GetValueOrDefault(id, "Supplier"), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rows = ids.Select(id =>
        {
            var purchase = purchases.GetValueOrDefault(id);
            return new SupplierReportRow(
                id,
                names.GetValueOrDefault(id, "Supplier"),
                purchase.Count,
                purchase.Net,
                paid.GetValueOrDefault(id),
                outstanding.GetValueOrDefault(id));
        }).ToList();

        return new SupplierReport(
            from,
            to,
            rows.Sum(row => row.PurchasesPaise),
            rows.Sum(row => row.PaidPaise),
            rows.Sum(row => row.OutstandingPaise),
            rows);
    }

    // -----------------------------------------------------------------------
    // Expenses
    // -----------------------------------------------------------------------

    /// <summary>
    /// Expense register in the range. Personal withdrawals stay in the list and category breakdown but
    /// are excluded from <see cref="ExpenseReport.BusinessTotalPaise"/>.
    /// </summary>
    public ExpenseReport Expenses(
        DateOnly from,
        DateOnly to,
        long? categoryId = null,
        CollectionMode? paymentMethod = null)
    {
        EnsureRange(from, to);

        var filter = new ExpenseFilter
        {
            From = from,
            To = to,
            CategoryId = categoryId,
            PaymentMethod = paymentMethod,
            IncludePersonalWithdrawals = true
        };

        var list = _expenses.List(filter);
        var business = list.Where(row => !row.IsPersonalWithdrawal).Sum(row => row.AmountPaise);
        var personal = list.Where(row => row.IsPersonalWithdrawal).Sum(row => row.AmountPaise);

        var byCategory = list
            .GroupBy(row => (row.CategoryId, row.CategoryName, row.IsPersonalWithdrawal))
            .Select(group => new ExpenseCategoryTotal(
                group.Key.CategoryId,
                group.Key.CategoryName,
                group.Key.IsPersonalWithdrawal,
                group.Sum(row => row.AmountPaise)))
            .OrderByDescending(row => row.AmountPaise)
            .ToList();

        var byDay = list
            .GroupBy(row => row.Date)
            .OrderBy(group => group.Key)
            .Select(group => new ExpenseDayRow(
                group.Key,
                group.Where(row => !row.IsPersonalWithdrawal).Sum(row => row.AmountPaise),
                group.Where(row => row.IsPersonalWithdrawal).Sum(row => row.AmountPaise)))
            .ToList();

        var byMethod = list
            .GroupBy(row => row.PaymentMethod)
            .Select(group => new ExpenseMethodTotal(group.Key, group.Sum(row => row.AmountPaise)))
            .OrderByDescending(row => row.AmountPaise)
            .ToList();

        return new ExpenseReport(from, to, business, personal, business + personal, byCategory, byDay, byMethod, list);
    }

    // -----------------------------------------------------------------------
    // Stock
    // -----------------------------------------------------------------------

    public StockReport Stock(DateOnly asOf)
    {
        using var connection = _database.Open();
        var latestPrices = LatestPurchasePrices(connection);
        var defaultPrices = ProductPurchasePrices(connection);

        var products = new List<(long Id, string Name, string Unit, decimal Minimum)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, name, unit, minimum_stock FROM product ORDER BY name COLLATE NOCASE;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                products.Add((reader.GetInt64(0), reader.GetString(1), UnitName(reader.GetInt32(2)), Quantity(reader.GetString(3))));
            }
        }

        var batches = new List<(long ProductId, decimal Quantity, DateOnly? Expiry)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT product_id, quantity, expiry_date
                FROM product_batch
                WHERE state = 0;
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var quantity = Quantity(reader.GetString(1));
                if (quantity <= 0)
                {
                    continue;
                }

                batches.Add((reader.GetInt64(0),
                    quantity,
                    reader.IsDBNull(2) ? null : Date(reader.GetString(2))));
            }
        }

        var nearLimit = asOf.AddDays(NearExpiryDays);
        var rows = products.Select(product =>
        {
            var own = batches.Where(batch => batch.ProductId == product.Id).ToList();
            var quantity = own.Sum(batch => batch.Quantity);
            var near = own.Where(batch => batch.Expiry.HasValue && batch.Expiry.Value >= asOf && batch.Expiry.Value <= nearLimit)
                .Sum(batch => batch.Quantity);
            var expired = own.Where(batch => batch.Expiry.HasValue && batch.Expiry.Value < asOf)
                .Sum(batch => batch.Quantity);
            var price = latestPrices.TryGetValue(product.Id, out var latest)
                ? latest
                : defaultPrices.GetValueOrDefault(product.Id);

            return new StockRow(
                product.Id,
                product.Name,
                product.Unit,
                quantity,
                price,
                Round(quantity * price),
                product.Minimum,
                product.Minimum > 0 && quantity <= product.Minimum,
                near,
                expired);
        }).ToList();

        return new StockReport(
            asOf,
            rows.Count,
            rows.Sum(row => row.ValuationPaise),
            rows,
            rows.Where(row => row.IsLowStock).ToList(),
            rows.Where(row => row.NearExpiryQuantity > 0).ToList(),
            rows.Where(row => row.ExpiredQuantity > 0).ToList());
    }

    // -----------------------------------------------------------------------
    // Profit
    // -----------------------------------------------------------------------

    public ProfitReport Profit(DateOnly from, DateOnly to)
    {
        EnsureRange(from, to);

        var sales = Sales(from, to);
        var products = Products(from, to);
        var expenses = _expenses.Totals(from, to);

        var grossProfit = sales.TaxablePaise - products.CostPaise;
        return new ProfitReport(
            from,
            to,
            sales.TaxablePaise,
            products.CostPaise,
            grossProfit,
            expenses.BusinessExpensePaise,
            grossProfit - expenses.BusinessExpensePaise,
            CostingMethod);
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static Dictionary<long, long> LatestPurchasePrices(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT pl.product_id, pl.rate_paise
            FROM purchase_line pl
            JOIN purchase p ON p.id = pl.purchase_id
            WHERE p.status = 0
            ORDER BY pl.product_id, p.invoice_date DESC, p.id DESC, pl.id DESC;
            """;

        var prices = new Dictionary<long, long>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            prices.TryAdd(reader.GetInt64(0), reader.GetInt64(1));
        }

        return prices;
    }

    private static Dictionary<long, long> ProductPurchasePrices(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, purchase_price_paise FROM product;";

        var prices = new Dictionary<long, long>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            prices[reader.GetInt64(0)] = reader.GetInt64(1);
        }

        return prices;
    }

    private static Dictionary<long, string> CustomerNames(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name FROM customer;";
        var names = new Dictionary<long, string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names[reader.GetInt64(0)] = reader.GetString(1);
        }

        return names;
    }

    private static Dictionary<long, string> SupplierNames(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name FROM supplier;";
        var names = new Dictionary<long, string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names[reader.GetInt64(0)] = reader.GetString(1);
        }

        return names;
    }

    private static bool IsWholesale(string category) =>
        category.Contains("wholesale", StringComparison.OrdinalIgnoreCase);

    private static void Add(Dictionary<long, long> map, long key, long value) =>
        map[key] = map.GetValueOrDefault(key) + value;

    private static long Round(decimal value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);

    private static decimal Quantity(string value) =>
        decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

    private static DateOnly Date(string value) =>
        DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void EnsureRange(DateOnly from, DateOnly to)
    {
        if (from > to)
        {
            throw new ArgumentOutOfRangeException(nameof(from), "The start date must not be after the end date.");
        }
    }

    private static string UnitName(int unit) => unit switch
    {
        1 => "Packet",
        2 => "Kg",
        3 => "Gram",
        4 => "Litre",
        5 => "ml",
        6 => "Quintal",
        7 => "Bag",
        8 => "Bottle",
        9 => "Piece",
        10 => "Dozen",
        _ => "Unit"
    };
}
