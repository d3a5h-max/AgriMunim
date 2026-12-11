namespace AgriMunim.Data;

public static class Migrations
{
    public static IReadOnlyList<(int Version, string Sql)> All { get; } = new[]
    {
        (1, """
            CREATE TABLE business (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                shop_name TEXT NOT NULL,
                owner_name TEXT NOT NULL,
                mobile_number TEXT NOT NULL,
                address_line TEXT NOT NULL DEFAULT '',
                village TEXT NOT NULL DEFAULT '',
                pin_code TEXT NOT NULL DEFAULT '',
                state_code INTEGER NOT NULL,
                gst_registration INTEGER NOT NULL DEFAULT 3,
                gstin TEXT NULL,
                business_type INTEGER NOT NULL DEFAULT 1,
                language TEXT NOT NULL DEFAULT 'en',
                invoice_language TEXT NOT NULL DEFAULT 'en',
                invoice_prefix TEXT NOT NULL DEFAULT 'INV',
                paper_size TEXT NOT NULL DEFAULT 'A4',
                financial_year TEXT NOT NULL DEFAULT '',
                pin_hash TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );

            CREATE TABLE app_log (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                created_at TEXT NOT NULL,
                level TEXT NOT NULL,
                source TEXT NOT NULL,
                message TEXT NOT NULL
            );

            CREATE INDEX ix_app_log_created_at ON app_log (created_at);
            """),

        (2, """
            CREATE TABLE product (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                brand TEXT NOT NULL DEFAULT '',
                category TEXT NOT NULL DEFAULT '',
                unit INTEGER NOT NULL,
                hsn_code TEXT NOT NULL DEFAULT '',
                gst_rate TEXT NOT NULL DEFAULT '18',
                mrp_paise INTEGER NOT NULL DEFAULT 0,
                purchase_price_paise INTEGER NOT NULL DEFAULT 0,
                selling_price_paise INTEGER NOT NULL DEFAULT 0,
                minimum_stock TEXT NOT NULL DEFAULT '0',
                requires_batch INTEGER NOT NULL DEFAULT 1,
                is_active INTEGER NOT NULL DEFAULT 1,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE product_batch (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                product_id INTEGER NOT NULL REFERENCES product(id),
                batch_number TEXT NOT NULL DEFAULT '',
                manufacture_date TEXT NULL,
                expiry_date TEXT NULL,
                quantity TEXT NOT NULL DEFAULT '0',
                cost_paise INTEGER NOT NULL DEFAULT 0,
                state INTEGER NOT NULL DEFAULT 0,
                received_at TEXT NOT NULL
            );

            CREATE TABLE stock_movement (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                product_id INTEGER NOT NULL REFERENCES product(id),
                batch_id INTEGER NULL REFERENCES product_batch(id),
                movement_type INTEGER NOT NULL,
                quantity TEXT NOT NULL,
                note TEXT NOT NULL DEFAULT '',
                created_at TEXT NOT NULL
            );

            CREATE INDEX ix_product_name ON product (name);
            CREATE INDEX ix_batch_product ON product_batch (product_id, expiry_date);
            CREATE INDEX ix_movement_product ON stock_movement (product_id, created_at);
            """),

        (3, """
            CREATE TABLE customer (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                mobile TEXT NOT NULL DEFAULT '',
                village TEXT NOT NULL DEFAULT '',
                category TEXT NOT NULL DEFAULT '',
                notes TEXT NOT NULL DEFAULT '',
                is_active INTEGER NOT NULL DEFAULT 1,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE invoice_sequence (
                financial_year TEXT PRIMARY KEY,
                next_number INTEGER NOT NULL
            );

            CREATE TABLE invoice (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                number TEXT NOT NULL UNIQUE,
                invoice_date TEXT NOT NULL,
                customer_id INTEGER NULL REFERENCES customer(id),
                customer_name TEXT NOT NULL DEFAULT '',
                inter_state INTEGER NOT NULL DEFAULT 0,
                sub_total_paise INTEGER NOT NULL DEFAULT 0,
                discount_paise INTEGER NOT NULL DEFAULT 0,
                taxable_paise INTEGER NOT NULL DEFAULT 0,
                cgst_paise INTEGER NOT NULL DEFAULT 0,
                sgst_paise INTEGER NOT NULL DEFAULT 0,
                igst_paise INTEGER NOT NULL DEFAULT 0,
                round_off_paise INTEGER NOT NULL DEFAULT 0,
                grand_total_paise INTEGER NOT NULL DEFAULT 0,
                paid_paise INTEGER NOT NULL DEFAULT 0,
                payment_mode INTEGER NOT NULL DEFAULT 1,
                status INTEGER NOT NULL DEFAULT 0,
                cancel_reason TEXT NOT NULL DEFAULT '',
                created_at TEXT NOT NULL
            );

            CREATE TABLE invoice_line (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                invoice_id INTEGER NOT NULL REFERENCES invoice(id),
                product_id INTEGER NOT NULL,
                batch_id INTEGER NULL REFERENCES product_batch(id),
                description TEXT NOT NULL,
                batch_number TEXT NOT NULL DEFAULT '',
                quantity TEXT NOT NULL,
                unit INTEGER NOT NULL,
                rate_paise INTEGER NOT NULL,
                discount_paise INTEGER NOT NULL DEFAULT 0,
                gst_rate TEXT NOT NULL DEFAULT '0',
                taxable_paise INTEGER NOT NULL DEFAULT 0,
                cgst_paise INTEGER NOT NULL DEFAULT 0,
                sgst_paise INTEGER NOT NULL DEFAULT 0,
                igst_paise INTEGER NOT NULL DEFAULT 0
            );

            CREATE INDEX ix_customer_name ON customer (name);
            CREATE INDEX ix_customer_mobile ON customer (mobile);
            CREATE INDEX ix_invoice_date ON invoice (invoice_date);
            CREATE INDEX ix_invoice_line ON invoice_line (invoice_id);
            """),

        (4, """
            ALTER TABLE invoice ADD COLUMN due_date TEXT NULL;

            CREATE TABLE payment_sequence (
                financial_year TEXT PRIMARY KEY,
                next_number INTEGER NOT NULL
            );

            CREATE TABLE payment (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                receipt_number TEXT NOT NULL,
                customer_id INTEGER NULL REFERENCES customer(id),
                customer_name TEXT NOT NULL DEFAULT '',
                payment_date TEXT NOT NULL,
                amount_paise INTEGER NOT NULL,
                mode INTEGER NOT NULL DEFAULT 1,
                reference TEXT NOT NULL DEFAULT '',
                note TEXT NOT NULL DEFAULT '',
                client_token TEXT NOT NULL DEFAULT '',
                created_at TEXT NOT NULL
            );

            CREATE TABLE payment_allocation (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                payment_id INTEGER NOT NULL REFERENCES payment(id),
                invoice_id INTEGER NOT NULL REFERENCES invoice(id),
                amount_paise INTEGER NOT NULL
            );

            CREATE UNIQUE INDEX ux_payment_receipt ON payment (receipt_number);
            CREATE UNIQUE INDEX ux_payment_token ON payment (client_token) WHERE client_token <> '';
            CREATE INDEX ix_payment_customer ON payment (customer_id, payment_date);
            CREATE INDEX ix_allocation_invoice ON payment_allocation (invoice_id);
            """),

        (5, """
            CREATE TABLE supplier (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                contact_person TEXT NOT NULL DEFAULT '',
                mobile TEXT NOT NULL DEFAULT '',
                gstin TEXT NOT NULL DEFAULT '',
                address_line TEXT NOT NULL DEFAULT '',
                city TEXT NOT NULL DEFAULT '',
                state_code INTEGER NOT NULL DEFAULT 27,
                notes TEXT NOT NULL DEFAULT '',
                is_active INTEGER NOT NULL DEFAULT 1,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE purchase_sequence (financial_year TEXT PRIMARY KEY, next_number INTEGER NOT NULL);
            CREATE TABLE purchase_order_sequence (financial_year TEXT PRIMARY KEY, next_number INTEGER NOT NULL);
            CREATE TABLE purchase_return_sequence (financial_year TEXT PRIMARY KEY, next_number INTEGER NOT NULL);
            CREATE TABLE supplier_payment_sequence (financial_year TEXT PRIMARY KEY, next_number INTEGER NOT NULL);

            CREATE TABLE purchase_order (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                number TEXT NOT NULL,
                supplier_id INTEGER NOT NULL REFERENCES supplier(id),
                supplier_name TEXT NOT NULL DEFAULT '',
                order_date TEXT NOT NULL,
                expected_date TEXT NULL,
                status INTEGER NOT NULL DEFAULT 0,
                notes TEXT NOT NULL DEFAULT '',
                created_at TEXT NOT NULL
            );

            CREATE TABLE purchase_order_line (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                order_id INTEGER NOT NULL REFERENCES purchase_order(id),
                product_id INTEGER NOT NULL REFERENCES product(id),
                product_name TEXT NOT NULL DEFAULT '',
                quantity_ordered TEXT NOT NULL,
                quantity_received TEXT NOT NULL DEFAULT '0',
                rate_paise INTEGER NOT NULL,
                gst_rate TEXT NOT NULL DEFAULT '0'
            );

            CREATE TABLE purchase (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                number TEXT NOT NULL,
                purchase_order_id INTEGER NULL,
                supplier_id INTEGER NOT NULL REFERENCES supplier(id),
                supplier_name TEXT NOT NULL DEFAULT '',
                supplier_invoice_number TEXT NOT NULL DEFAULT '',
                invoice_date TEXT NOT NULL,
                due_date TEXT NULL,
                sub_total_paise INTEGER NOT NULL DEFAULT 0,
                taxable_paise INTEGER NOT NULL DEFAULT 0,
                cgst_paise INTEGER NOT NULL DEFAULT 0,
                sgst_paise INTEGER NOT NULL DEFAULT 0,
                igst_paise INTEGER NOT NULL DEFAULT 0,
                tax_paise INTEGER NOT NULL DEFAULT 0,
                round_off_paise INTEGER NOT NULL DEFAULT 0,
                grand_total_paise INTEGER NOT NULL DEFAULT 0,
                paid_paise INTEGER NOT NULL DEFAULT 0,
                credited_paise INTEGER NOT NULL DEFAULT 0,
                status INTEGER NOT NULL DEFAULT 0,
                notes TEXT NOT NULL DEFAULT '',
                created_at TEXT NOT NULL
            );

            CREATE TABLE purchase_line (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                purchase_id INTEGER NOT NULL REFERENCES purchase(id),
                product_id INTEGER NOT NULL REFERENCES product(id),
                product_name TEXT NOT NULL DEFAULT '',
                batch_id INTEGER NULL REFERENCES product_batch(id),
                batch_number TEXT NOT NULL DEFAULT '',
                expiry_date TEXT NULL,
                quantity_ordered TEXT NOT NULL,
                quantity_received TEXT NOT NULL,
                rate_paise INTEGER NOT NULL,
                gst_rate TEXT NOT NULL DEFAULT '0',
                taxable_paise INTEGER NOT NULL DEFAULT 0,
                tax_paise INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE supplier_payment (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                receipt_number TEXT NOT NULL,
                supplier_id INTEGER NOT NULL REFERENCES supplier(id),
                supplier_name TEXT NOT NULL DEFAULT '',
                payment_date TEXT NOT NULL,
                amount_paise INTEGER NOT NULL,
                mode INTEGER NOT NULL DEFAULT 1,
                reference TEXT NOT NULL DEFAULT '',
                note TEXT NOT NULL DEFAULT '',
                client_token TEXT NOT NULL DEFAULT '',
                created_at TEXT NOT NULL
            );

            CREATE TABLE supplier_payment_allocation (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                payment_id INTEGER NOT NULL REFERENCES supplier_payment(id),
                purchase_id INTEGER NOT NULL REFERENCES purchase(id),
                amount_paise INTEGER NOT NULL
            );

            CREATE TABLE purchase_return (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                number TEXT NOT NULL,
                purchase_id INTEGER NOT NULL REFERENCES purchase(id),
                supplier_id INTEGER NOT NULL REFERENCES supplier(id),
                return_date TEXT NOT NULL,
                reason TEXT NOT NULL DEFAULT '',
                credit_note INTEGER NOT NULL DEFAULT 1,
                total_paise INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL
            );

            CREATE TABLE purchase_return_line (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                return_id INTEGER NOT NULL REFERENCES purchase_return(id),
                purchase_line_id INTEGER NOT NULL REFERENCES purchase_line(id),
                product_id INTEGER NOT NULL REFERENCES product(id),
                product_name TEXT NOT NULL DEFAULT '',
                batch_id INTEGER NULL REFERENCES product_batch(id),
                quantity TEXT NOT NULL,
                rate_paise INTEGER NOT NULL,
                amount_paise INTEGER NOT NULL
            );

            CREATE UNIQUE INDEX ux_purchase_number ON purchase (number);
            CREATE UNIQUE INDEX ux_supplier_receipt ON supplier_payment (receipt_number);
            CREATE UNIQUE INDEX ux_supplier_token ON supplier_payment (client_token) WHERE client_token <> '';
            CREATE INDEX ix_purchase_supplier ON purchase (supplier_id, invoice_date);
            CREATE INDEX ix_purchase_line ON purchase_line (purchase_id);
            CREATE INDEX ix_purchase_order_supplier ON purchase_order (supplier_id, order_date);
            CREATE INDEX ix_order_line ON purchase_order_line (order_id);
            CREATE INDEX ix_supplier_payment ON supplier_payment (supplier_id, payment_date);
            CREATE INDEX ix_supplier_allocation ON supplier_payment_allocation (purchase_id);
            CREATE INDEX ix_purchase_return ON purchase_return (purchase_id);
            """),

        (6, """
            CREATE TABLE expense_category (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                is_system INTEGER NOT NULL DEFAULT 0,
                is_personal_withdrawal INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL
            );

            CREATE TABLE expense (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                expense_date TEXT NOT NULL,
                category_id INTEGER NOT NULL REFERENCES expense_category(id),
                amount_paise INTEGER NOT NULL CHECK (amount_paise > 0),
                payment_method INTEGER NOT NULL,
                description TEXT NULL,
                is_personal_withdrawal INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL
            );

            CREATE INDEX ix_expense_date ON expense (expense_date);
            CREATE INDEX ix_expense_category_date ON expense (category_id, expense_date);
            CREATE INDEX ix_expense_payment_method ON expense (payment_method);

            -- 0 = money taken from a customer / paid to a supplier, 1 = money moved by billing / a purchase.
            -- Cash-position reports use this only to label the two halves of the same cash movement.
            ALTER TABLE payment ADD COLUMN source INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE supplier_payment ADD COLUMN source INTEGER NOT NULL DEFAULT 0;

            INSERT OR IGNORE INTO expense_category (name, is_system, is_personal_withdrawal, created_at)
            VALUES
                ('Rent', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Electricity', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Salaries', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Transport/Loading', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Packaging and Stationery', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Fuel', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Repairs', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Other', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Licence and Fees', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Bank Charges', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Tea and Refreshments', 1, 0, strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
                ('Personal Withdrawal', 1, 1, strftime('%Y-%m-%dT%H:%M:%fZ', 'now'));
            """),

        (7, """
            CREATE TABLE held_bill (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                created_at TEXT NOT NULL,
                customer_id INTEGER NULL REFERENCES customer(id),
                customer_name TEXT NOT NULL DEFAULT '',
                line_count INTEGER NOT NULL DEFAULT 0,
                approx_total_paise INTEGER NOT NULL DEFAULT 0,
                payload TEXT NOT NULL
            );

            CREATE INDEX ix_held_bill_created_at ON held_bill (created_at);
            """),

        (8, """
            ALTER TABLE invoice ADD COLUMN credited_paise INTEGER NOT NULL DEFAULT 0;

            CREATE TABLE sale_return (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                number TEXT NOT NULL UNIQUE,
                invoice_id INTEGER NOT NULL REFERENCES invoice(id),
                customer_id INTEGER NULL REFERENCES customer(id),
                return_date TEXT NOT NULL,
                reason TEXT NOT NULL DEFAULT '',
                settlement INTEGER NOT NULL DEFAULT 1,
                refund_paise INTEGER NOT NULL DEFAULT 0,
                total_paise INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL
            );

            CREATE TABLE sale_return_line (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                return_id INTEGER NOT NULL REFERENCES sale_return(id),
                invoice_line_id INTEGER NOT NULL REFERENCES invoice_line(id),
                product_id INTEGER NOT NULL REFERENCES product(id),
                batch_id INTEGER NULL REFERENCES product_batch(id),
                product_name TEXT NOT NULL DEFAULT '',
                batch_number TEXT NOT NULL DEFAULT '',
                condition INTEGER NOT NULL DEFAULT 1,
                quantity TEXT NOT NULL,
                rate_paise INTEGER NOT NULL DEFAULT 0,
                taxable_paise INTEGER NOT NULL DEFAULT 0,
                tax_paise INTEGER NOT NULL DEFAULT 0,
                total_paise INTEGER NOT NULL DEFAULT 0,
                restocked INTEGER NOT NULL DEFAULT 0
            );

            CREATE INDEX ix_sale_return_invoice ON sale_return (invoice_id);
            CREATE INDEX ix_sale_return_line_return ON sale_return_line (return_id);
            CREATE INDEX ix_sale_return_line_invoice_line ON sale_return_line (invoice_line_id);

            CREATE TABLE sale_return_sequence (financial_year TEXT PRIMARY KEY, next_number INTEGER NOT NULL);
            """),

        (9, """
            ALTER TABLE purchase_return ADD COLUMN refund_paise INTEGER NOT NULL DEFAULT 0;
            """),
    };
}
