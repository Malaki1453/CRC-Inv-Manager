namespace CastRightCatchInvManagement
{
    /// <summary>Add or edit a customer or vendor. History tabs cover description, sales or purchases, invoices, and bank transactions.</summary>
    internal sealed class PartyEditForm : Form
    {
        private readonly bool _vendor;
        private readonly string _originalCode;
        private readonly TextBox _code;
        private readonly TextBox _name;
        private readonly TextBox _company;
        private readonly TextBox _phone;
        private readonly TextBox _balance;
        private readonly TextBox _notes;
        private readonly TextBox _contact;
        private readonly TextBox _address;
        private readonly CheckBox _shipDifferent;
        private readonly TextBox _shipping;
        private readonly Panel _shippingHost;
        private readonly TextBox _email;
        private readonly TextBox _terms;
        private readonly TextBox _extra;
        private readonly ComboBox _type;
        private readonly TextBox _established;
        private readonly TextBox _routing;
        private readonly TextBox _account;
        private string _storedAccount = "";
        private readonly Label _subtitle;

        /// <summary>Open the New Customer page.</summary>
        public static void OpenCustomerNew() => AddCustomer.OpenNew();

        /// <summary>Modal: edit this customer row.</summary>
        public static void OpenCustomerEdit(Dictionary<string, string> record) => AddCustomer.OpenEdit(record);

        /// <summary>Open the New Vendor page.</summary>
        public static void OpenVendorNew() => AddVendor.OpenNew();

        /// <summary>Open the New Vendor page with this row loaded for edit.</summary>
        public static void OpenVendorEdit(Dictionary<string, string> record) => AddVendor.OpenEdit(record);

        /// <summary>Show the dialog; save writes to the live customers or vendors table.</summary>
        private static void ShowEdit(bool vendor, Dictionary<string, string>? record)
        {
            using var form = new PartyEditForm(vendor, record);
            form.ShowDialog();
        }

        /// <summary>Build identity, banking, and history for add or edit.</summary>
        private PartyEditForm(bool vendor, Dictionary<string, string>? record)
        {
            _vendor = vendor;
            _originalCode = record == null ? "" : DataFiles.GetRecord(record, "Code").Trim();
            bool editing = _originalCode.Length > 0;
            string kind = vendor ? "Vendor" : "Customer";

            Text = editing ? "Edit " + kind : "Add " + kind;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = true;
            MaximizeBox = true;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = new SizeF(7F, 15F);
            ClientSize = new Size(780, 860);
            MinimumSize = new Size(640, 680);
            BackColor = Theme.Cream;
            Font = Theme.Body;
            ForeColor = Theme.Ink;
            // Match other CRC dialogs when the brand icon is present.
            if (BrandAssets.AppIcon != null)
                Icon = BrandAssets.AppIcon;

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 72,
                BackColor = Theme.Paper,
                Padding = new Padding(24, 8, 24, 0)
            };
            var gold = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 3,
                BackColor = Theme.Gold
            };
            var title = new Label
            {
                Text = Text,
                Dock = DockStyle.Top,
                Height = 36,
                Font = Theme.PageTitle,
                ForeColor = Theme.Navy,
                TextAlign = ContentAlignment.BottomLeft
            };
            _subtitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 22,
                Font = Theme.Small,
                ForeColor = Theme.Muted,
                TextAlign = ContentAlignment.TopLeft
            };
            header.Controls.Add(_subtitle);
            header.Controls.Add(title);
            header.Controls.Add(gold);

            var save = new Button
            {
                Text = editing ? "Save" : "Add " + kind,
                Size = new Size(editing ? 110 : 140, 34)
            };
            Theme.StyleGoldButton(save);
            save.Click += (_, _) =>
            {
                // Close only after a successful write or queued confirm.
                if (SaveRecord())
                    DialogResult = DialogResult.OK;
            };
            var cancel = new Button
            {
                Text = "Cancel",
                Size = new Size(96, 34),
                DialogResult = DialogResult.Cancel
            };
            Theme.StyleOutlineButton(cancel);
            CancelButton = cancel;

            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 60,
                BackColor = Theme.Paper,
                Padding = new Padding(20, 12, 20, 12)
            };
            footer.Paint += (_, e) =>
            {
                using var line = new SolidBrush(Theme.Gold);
                e.Graphics.FillRectangle(line, 0, 0, footer.Width, 2);
            };
            footer.Controls.Add(save);
            footer.Controls.Add(cancel);
            footer.Resize += (_, _) =>
            {
                save.Location = new Point(Math.Max(140, footer.Width - save.Width - 128), 13);
                cancel.Location = new Point(Math.Max(20, footer.Width - 116), 13);
            };

            _contact = new TextBox { Visible = false };
            _email = new TextBox { Visible = false };
            _address = new TextBox { Visible = false };
            _shipDifferent = new CheckBox { Visible = false };
            _shipping = new TextBox { Visible = false };
            _shippingHost = new Panel { Visible = false };
            _established = new TextBox { Visible = false };

            CardPanel identity;
            // Vendor layout omits email/address and uses Type plus computed current balance.
            if (vendor)
            {
                identity = Section("Identity", 180, 4, out var grid);
                _code = PutField(grid, 0, 0, "CODE");
                _name = PutField(grid, 1, 0, "COMPANY");
                _company = PutField(grid, 2, 0, "DBA");
                _phone = PutField(grid, 3, 0, "PHONE");
                _terms = PutField(grid, 0, 1, "TERMS");
                _type = PutCombo(grid, 1, 1, "TYPE");
                _contact = PutField(grid, 2, 1, "CONTACT NAME");
                _balance = PutField(grid, 3, 1, "CURRENT BALANCE");
                _extra = new TextBox { Visible = false };
                SetRowHeights(grid, 56, 56);
                _contact.PlaceholderText = "Who we talk to";
                _balance.PlaceholderText = "From lots and bank";
                Theme.StyleComputedField(_balance);
                FillVendorTypes(_type, record == null ? "" : DataFiles.GetRecord(record, "Type"));
            }
            // Customer identity uses email, billing/shipping address, and credit instead of Type/amount.
            else
            {
                identity = Section("Identity", 420, 4, out var grid);
                _code = PutField(grid, 0, 0, "CODE");
                _name = PutField(grid, 1, 0, "COMPANY");
                _company = PutField(grid, 2, 0, "DBA");
                _phone = PutField(grid, 3, 0, "PHONE");
                _contact = PutField(grid, 0, 1, "CONTACT NAME");
                _email = PutField(grid, 1, 1, "EMAIL");
                _terms = PutField(grid, 2, 1, "TERMS");
                _extra = PutField(grid, 3, 1, "CREDIT LIMIT");
                _type = new ComboBox { Visible = false };
                _balance = PutField(grid, 0, 2, "CURRENT BALANCE");
                _established = PutField(grid, 1, 2, "ESTABLISHED");
                _address = PutField(grid, 0, 3, "BILLING ADDRESS", colSpan: 4, multiline: true);
                _shipDifferent = PutCheck(grid, 0, 4, "Shipping address is different", colSpan: 4);
                _shipping = PutField(grid, 0, 5, "SHIPPING ADDRESS", colSpan: 4, multiline: true);
                _shippingHost = _shipping.Parent as Panel ?? _shippingHost;
                SetRowHeights(grid, 56, 56, 56, 80, 36, 80);
                _contact.PlaceholderText = "Who we talk to";
                _email.PlaceholderText = "name@company.com";
                _extra.PlaceholderText = "0.00";
                _address.PlaceholderText = "Street, city, state, ZIP";
                _shipping.PlaceholderText = "Street, city, state, ZIP";
                _balance.PlaceholderText = "From open invoices";
                Theme.StyleComputedField(_balance);
            }

            _code.PlaceholderText = vendor ? "V-1001" : "C-1001";
            _name.PlaceholderText = "Company name";
            _company.PlaceholderText = "DBA";
            _phone.PlaceholderText = "(253) 000-0000";
            _terms.PlaceholderText = "NET 15";
            if (_vendor)
                _balance.PlaceholderText = "From lots and bank";
            if (!_vendor)
                MoneyFormat.BindInput(_extra);
            identity.Dock = DockStyle.Top;

            var banking = Section("Banking", 108, 2, out var bankGrid);
            _routing = PutField(bankGrid, 0, 0, "ROUTING NUMBER");
            _account = PutField(bankGrid, 1, 0, "ACCOUNT NUMBER");
            SetRowHeights(bankGrid, 56);
            _routing.PlaceholderText = "9-digit routing number";
            _account.PlaceholderText = "Full account number — only last 4 is shown after save";
            _account.GotFocus += (_, _) =>
            {
                // Masked last-4 is not a new account number to save.
                if (_account.Text.Contains('•'))
                    _account.SelectAll();
            };
            banking.Dock = DockStyle.Top;

            _notes = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                AcceptsReturn = true,
                AcceptsTab = false,
                Dock = DockStyle.Fill,
                PlaceholderText = vendor
                    ? "Notes about this vendor"
                    : "Notes about this customer"
            };
            Theme.StyleField(_notes);
            var history = BuildHistoryCard(vendor, record, _notes);

            // Editing prefills identity and banking from the row.
            if (record != null)
            {
                _code.Text = DataFiles.GetRecord(record, "Code");
                _name.Text = DataFiles.GetRecord(record, "Name");
                _company.Text = DataFiles.GetRecord(record, "Company");
                _phone.Text = DataFiles.GetRecord(record, "Phone");
                _terms.Text = DataFiles.GetRecord(record, "Terms");
                _notes.Text = First(record, "Description", "Notes");
                // Vendor layout omits email/address and uses Type plus computed current balance.
                if (vendor)
                {
                    _contact.Text = DataFiles.GetRecord(record, "Contact Name");
                    _balance.Text = MoneyFormat.Display(DataFiles.VendorCurrentBalance(record));
                }
                // Prefill customer-only fields from the existing row.
                else
                {
                    string credit = DataFiles.GetRecord(record, "Credit Limit");
                    if (credit.Trim().Length == 0)
                        credit = DataFiles.GetRecord(record, "Amount");
                    _extra.Text = MoneyFormat.Display(credit);
                    LoadCustomerBalance(record);
                    _contact.Text = DataFiles.GetRecord(record, "Contact Name");
                    _email.Text = DataFiles.GetRecord(record, "Email");
                    _address.Text = DataFiles.CustomerBillingAddress(record);
                    string shipping = DataFiles.GetRecord(record, DataFiles.ShippingAddressColumn).Trim();
                    _shipping.Text = shipping;
                    _shipDifferent.Checked = shipping.Length > 0 &&
                        !shipping.Equals(_address.Text.Trim(), StringComparison.OrdinalIgnoreCase);
                    _established.Text = DataFiles.GetRecord(record, "Established");
                }

                _routing.Text = DataFiles.GetRecord(record, DataFiles.RoutingNumber);
                _storedAccount = DataFiles.DigitsOnly(DataFiles.GetRecord(record, DataFiles.AccountNumber));
                _account.Text = DataFiles.MaskAccountNumber(_storedAccount);
            }
            else
            {
                _balance.Text = MoneyFormat.Display(0m);
            }

            UpdateSubtitle();
            _name.TextChanged += (_, _) => UpdateSubtitle();
            _code.TextChanged += (_, _) => UpdateSubtitle();
            _company.TextChanged += (_, _) => UpdateSubtitle();

            var topHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = identity.Height + banking.Height + 28,
                BackColor = Theme.Cream,
                Padding = new Padding(20, 16, 20, 12)
            };
            topHost.Controls.Add(banking);
            topHost.Controls.Add(identity);
            if (!_vendor)
            {
                _shipDifferent.CheckedChanged += (_, _) => SyncShipping(identity, banking, topHost);
                SyncShipping(identity, banking, topHost);
            }

            var bottomHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Cream,
                Padding = new Padding(20, 0, 20, 8)
            };
            history.Dock = DockStyle.Fill;
            bottomHost.Controls.Add(history);

            Controls.Add(bottomHost);
            Controls.Add(topHost);
            Controls.Add(footer);
            Controls.Add(header);
        }

        /// <summary>Show shipping fields only when the box is checked.</summary>
        private void SyncShipping(CardPanel identity, CardPanel banking, Panel topHost)
        {
            bool on = _shipDifferent.Checked;
            _shippingHost.Visible = on;
            identity.Height = on ? 500 : 420;
            topHost.Height = identity.Height + banking.Height + 28;
        }

        /// <summary>Fill current balance from open invoices on a worker so the dialog stays responsive.</summary>
        private void LoadCustomerBalance(Dictionary<string, string> record)
        {
            _balance.Text = "";
            var snapshot = new Dictionary<string, string>(record, StringComparer.OrdinalIgnoreCase);
            Task.Run(() =>
            {
                decimal owed = DataFiles.CustomerCurrentBalance(snapshot);
                void Apply()
                {
                    if (IsDisposed)
                        return;
                    _balance.Text = MoneyFormat.Display(owed);
                }

                if (IsHandleCreated)
                {
                    BeginInvoke(Apply);
                    return;
                }

                EventHandler? once = null;
                once = (_, _) =>
                {
                    HandleCreated -= once;
                    Apply();
                };
                HandleCreated += once;
                if (IsHandleCreated)
                {
                    HandleCreated -= once;
                    Apply();
                }
            });
        }

        /// <summary>Header subtitle from company, name, and code as they type.</summary>
        private void UpdateSubtitle()
        {
            string name = _name.Text.Trim();
            string company = _company.Text.Trim();
            string code = _code.Text.Trim();
            var parts = new List<string>();
            // Company is extra context only when it differs from the name.
            if (company.Length > 0 && !company.Equals(name, StringComparison.OrdinalIgnoreCase))
                parts.Add(company);
            // Use name when company is blank or the same.
            else if (name.Length > 0)
                parts.Add(name);
            // Code helps staff find the same row in the lookup grid.
            if (code.Length > 0)
                parts.Add(code);
            _subtitle.Text = parts.Count > 0
                ? string.Join("  ·  ", parts)
                : (_vendor ? "Vendor record" : "Customer record");
        }

        /// <summary>Insert or replace the customer/vendor by Code. Returns false if validation fails.</summary>
        private bool SaveRecord()
        {
            // Cannot write a party without a database.
            if (!AppLock.HasFolder())
            {
                MessageBox.Show(AppLock.NeedStoreMessage(), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            string code = _code.Text.Trim();
            string name = _name.Text.Trim();
            // Code and name are required identity.
            if (code.Length == 0 || name.Length == 0)
            {
                MessageBox.Show("Enter a code and a company.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            string baseName = _vendor ? DataFiles.Vendors : DataFiles.Customers;
            bool exists = DataFiles.ReadAllRecords(baseName).Any(record =>
                DataFiles.GetRecord(record, "Code").Equals(code, StringComparison.OrdinalIgnoreCase));
            // Do not steal another party’s code when renaming.
            if (exists && !code.Equals(_originalCode, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("That code is already in use.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Code"] = code,
                ["Name"] = name,
                ["Company"] = _company.Text.Trim(),
                ["Phone"] = _phone.Text.Trim(),
                ["Notes"] = _notes.Text.Trim(),
                ["Description"] = _notes.Text.Trim(),
                ["Terms"] = _terms.Text.Trim(),
                [DataFiles.RoutingNumber] = DataFiles.DigitsOnly(_routing.Text),
                [DataFiles.AccountNumber] = DataFiles.ResolveAccountNumber(_account.Text, _storedAccount)
            };
            // This dialog does not edit Bank Accounts; keep names already on the row.
            if (_originalCode.Length > 0)
            {
                foreach (var record in DataFiles.ReadAllRecords(baseName))
                {
                    if (!DataFiles.GetRecord(record, "Code")
                            .Equals(_originalCode, StringComparison.OrdinalIgnoreCase))
                        continue;
                    fields[DataFiles.BankAccountsColumn] =
                        DataFiles.GetRecord(record, DataFiles.BankAccountsColumn);
                    break;
                }
            }

            // Vendors store Type and computed current balance; customers store email/address/credit.
            if (_vendor)
            {
                string type = (_type.SelectedItem as string ?? _type.Text).Trim();
                // Vendor Type is required so lookup filters can match.
                if (type.Length == 0)
                {
                    MessageBox.Show("Choose a type.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }

                fields["Type"] = type;
                fields["Contact Name"] = _contact.Text.Trim();
                DataFiles.ApplyVendorCurrentBalance(fields, code, name, _company.Text.Trim());
            }
            // Persist customer credit, email, and address instead of Type/amount.
            else
            {
                fields["Credit Limit"] = MoneyFormat.Store(_extra.Text);
                fields["Contact Name"] = _contact.Text.Trim();
                fields["Email"] = _email.Text.Trim();
                string billing = _address.Text.Trim();
                string shipping = _shipDifferent.Checked ? _shipping.Text.Trim() : "";
                if (shipping.Equals(billing, StringComparison.OrdinalIgnoreCase))
                    shipping = "";
                fields["Address"] = billing;
                fields[DataFiles.ShippingAddressColumn] = shipping;
                fields["Established"] = _established.Text.Trim();
                DataFiles.ApplyCustomerCurrentBalance(fields, code, name, _company.Text.Trim());
            }

            // Mutate can throw if the database is locked.
            try
            {
                MutateResult result;
                // Editing replaces the existing code row.
                if (_originalCode.Length > 0)
                {
                    result = DataFiles.MutateUpdate(
                        baseName,
                        record => DataFiles.GetRecord(record, "Code")
                            .Equals(_originalCode, StringComparison.OrdinalIgnoreCase),
                        fields);
                }
                // New records insert a row instead of replacing an existing code.
                else
                {
                    result = DataFiles.MutateInsert(baseName, fields);
                }

                // Validation or write errors keep the dialog open.
                if (!result.Ok)
                {
                    MessageBox.Show(result.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }

                // Confirm-first users need to know the row is waiting on Review.
                if (result.Queued)
                    MessageBox.Show(result.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);

                return true;
            }
            // Keep the dialog open so they can retry.
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        /// <summary>First non-blank field among the given keys.</summary>
        private static string First(Dictionary<string, string> record, params string[] keys)
        {
            foreach (var key in keys)
            {
                string value = DataFiles.GetRecord(record, key).Trim();
                // Prefer the first populated identity field.
                if (value.Length > 0)
                    return value;
            }

            return "";
        }

        /// <summary>Absolute row heights, or 100% for a 0 sentinel.</summary>
        private static void SetRowHeights(TableLayoutPanel grid, params int[] heights)
        {
            grid.RowStyles.Clear();
            grid.RowCount = heights.Length;
            for (int i = 0; i < heights.Length; i++)
            {
                grid.RowStyles.Add(heights[i] <= 0
                    ? new RowStyle(SizeType.Percent, 100)
                    : new RowStyle(SizeType.Absolute, heights[i]));
            }
        }

        /// <summary>
        /// One History card with tabs: Description (text), Sales or Purchases, and Bank transactions.
        /// </summary>
        internal static CardPanel BuildHistoryCard(
            bool vendor,
            Dictionary<string, string>? record,
            TextBox notes)
        {
            string code = record == null ? "" : DataFiles.GetRecord(record, "Code");
            string name = record == null ? "" : DataFiles.PartyCompanyName(record);
            string company = record == null ? "" : DataFiles.PartyDba(record);

            var card = new CardPanel
            {
                Height = 360,
                Padding = new Padding(8, 8, 8, 8)
            };

            var tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = Theme.BodyBold,
                Padding = new Point(14, 6),
                SizeMode = TabSizeMode.Fixed,
                ItemSize = new Size(128, 30),
                DrawMode = TabDrawMode.OwnerDrawFixed
            };
            tabs.DrawItem += PaintHistoryTab;

            var descPage = new TabPage("Description")
            {
                BackColor = Theme.Paper,
                Padding = new Padding(8)
            };
            descPage.Controls.Add(notes);

            var lines = MakeHistoryGrid();
            // Vendor layout omits email/address and uses Type/amount.
            if (vendor)
                FillPurchases(lines, code, name);
            // Customer history lists sales, not purchases.
            else
                FillSales(lines, code, name);
            var linesPage = new TabPage(vendor ? "Purchases" : "Sales")
            {
                BackColor = Theme.Paper,
                Padding = new Padding(8)
            };
            lines.Dock = DockStyle.Fill;
            linesPage.Controls.Add(lines);

            var invoicesPage = new TabPage("Invoices")
            {
                BackColor = Theme.Paper,
                Padding = new Padding(8)
            };
            var invoiceHost = BuildInvoiceGridHost(vendor, record);
            invoiceHost.Dock = DockStyle.Fill;
            invoicesPage.Controls.Add(invoiceHost);

            var bank = MakeHistoryGrid();
            BankFeed.EnsurePartyColumns(bank, vendor);
            bank.CellDoubleClick += (_, e) =>
            {
                // Header or placeholder rows are not a statement to open.
                if (e.RowIndex < 0 || e.RowIndex >= bank.Rows.Count)
                    return;
                if (bank.Rows[e.RowIndex].Tag is not Dictionary<string, string> row)
                    return;
                Dictionary<string, string>? invoice = null;
                foreach (var invoiceNumber in BankFeed.InvoiceNumbers(row))
                {
                    invoice = DataFiles.FindInvoice(invoiceNumber);
                    if (invoice != null)
                        break;
                }

                // No invoice tag: leftover credit or a bank memo, not a payment match.
                if (invoice == null)
                    return;
                RecordDetailsForm.ShowRecord(bank.FindForm(), "Invoice", invoice, DataFiles.Invoices);
            };
            BankFeed.BindUnmatchMenu(
                bank,
                after: () => LoadPartyBankGrid(bank, vendor, code, name, company));
            LoadPartyBankGrid(bank, vendor, code, name, company);
            var bankPage = new TabPage("Bank transactions")
            {
                BackColor = Theme.Paper,
                Padding = new Padding(8)
            };
            bank.Dock = DockStyle.Fill;
            bankPage.Controls.Add(bank);

            tabs.TabPages.Add(descPage);
            tabs.TabPages.Add(linesPage);
            tabs.TabPages.Add(invoicesPage);
            tabs.TabPages.Add(bankPage);
            card.Controls.Add(tabs);
            return card;
        }

        /// <summary>Owner-draw history tabs with a gold underline when selected.</summary>
        private static void PaintHistoryTab(object? sender, DrawItemEventArgs e)
        {
            // Owner-draw can fire for a removed tab.
            if (sender is not TabControl tabs || e.Index < 0 || e.Index >= tabs.TabCount)
                return;

            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            var bounds = e.Bounds;
            using var fill = new SolidBrush(selected ? Theme.Paper : Theme.Cream);
            e.Graphics.FillRectangle(fill, bounds);
            TextRenderer.DrawText(
                e.Graphics,
                tabs.TabPages[e.Index].Text,
                Theme.BodyBold,
                bounds,
                selected ? Theme.Navy : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            // Gold underline marks the active history tab.
            if (selected)
            {
                using var gold = new SolidBrush(Theme.Gold);
                e.Graphics.FillRectangle(gold, bounds.X, bounds.Bottom - 3, bounds.Width, 3);
            }
        }

        /// <summary>Fill the bank-transactions tab on a worker so opening history stays responsive.</summary>
        private static void LoadPartyBankGrid(
            DataGridView grid,
            bool vendor,
            string code,
            string name,
            string company)
        {
            Theme.FadeGrid(grid, true);
            Task.Run(() =>
            {
                List<Dictionary<string, string>> rows;
                try
                {
                    rows = vendor
                        ? BankFeed.TransactionsForVendor(code, name, company)
                        : BankFeed.TransactionsForCustomer(code, name, company);
                }
                catch
                {
                    rows = new List<Dictionary<string, string>>();
                }

                void Apply()
                {
                    if (grid.IsDisposed)
                        return;
                    BankFeed.EnsurePartyColumns(grid, vendor);
                    BankFeed.FillStatementRows(grid, rows, vendor, "No bank transactions yet");
                    Theme.FadeGrid(grid, false);
                }

                if (grid.IsHandleCreated)
                    grid.BeginInvoke(Apply);
                else
                    grid.HandleCreated += (_, _) => Apply();
            });
        }

        /// <summary>Read-only grid used for sales, purchases, or bank lines.</summary>
        private static DataGridView MakeHistoryGrid()
        {
            var grid = new DataGridView
            {
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false
            };
            Theme.StyleGrid(grid);
            return grid;
        }

        /// <summary>Customer sales history: SO, invoice, dates, and amounts.</summary>
        private static void FillSales(DataGridView grid, string code, string name)
        {
            grid.Columns.Clear();
            grid.Columns.Add("Ship Date", "Ship Date");
            grid.Columns.Add("SO #", "SO #");
            grid.Columns.Add("PO #", "PO #");
            grid.Columns.Add("Item Code", "Item Code");
            grid.Columns.Add("Amount", "Amount");

            // Blank parties have no history to load.
            if (code.Length > 0 || name.Length > 0)
            {
                foreach (var sale in DataFiles.VisibleRecords(DataFiles.Sales))
                {
                    // Skip queued adds and other customers’ sales.
                    if (DataFiles.IsWaitingAdd(sale) || !DataFiles.MatchesCustomer(sale, code, name))
                        continue;
                    grid.Rows.Add(
                        DataFiles.GetRecord(sale, "Ship Date"),
                        DataFiles.GetRecord(sale, "SO #"),
                        DataFiles.SalePo(sale),
                        DataFiles.GetRecord(sale, "Item Code"),
                        DataFiles.GetRecord(sale, "Amount"));
                }
            }

            // Placeholder so the history tab is not a blank hole.
            if (grid.Rows.Count == 0)
                grid.Rows.Add("No sales yet", "", "", "", "");
        }

        /// <summary>Vendor purchase history: PO, dates, and amounts.</summary>
        private static void FillPurchases(DataGridView grid, string code, string name)
        {
            grid.Columns.Clear();
            grid.Columns.Add("Ship Date", "Ship Date");
            grid.Columns.Add("PO #", "PO #");
            grid.Columns.Add("Item Code", "Item Code");
            grid.Columns.Add("Species", "Species");
            grid.Columns.Add("Total Cost", "Total Cost");

            // Blank parties have no history to load.
            if (code.Length > 0 || name.Length > 0)
            {
                foreach (var purchase in DataFiles.VisibleRecords(DataFiles.PurchaseSales))
                {
                    // Skip queued adds and other vendors’ purchases.
                    if (DataFiles.IsWaitingAdd(purchase) || !DataFiles.MatchesVendor(purchase, code, name))
                        continue;
                    grid.Rows.Add(
                        DataFiles.GetRecord(purchase, "Ship Date"),
                        DataFiles.GetRecord(purchase, "PO #"),
                        DataFiles.GetRecord(purchase, "Item Code"),
                        DataFiles.GetRecord(purchase, "Description"),
                        DataFiles.GetRecord(purchase, "Total Cost"));
                }
            }

            // Placeholder so the history tab is not a blank hole.
            if (grid.Rows.Count == 0)
                grid.Rows.Add("No purchases yet", "", "", "", "");
        }

        /// <summary>
        /// Invoices tab: same grid as Invoices (filters, + columns, Receive Payment),
        /// limited to this customer or vendor and without that party's name column.
        /// </summary>
        private static Control BuildInvoiceGridHost(bool vendor, Dictionary<string, string>? record)
        {
            var grid = MakeHistoryGrid();
            grid.Dock = DockStyle.Fill;
            var columnSearch = new ColumnSearch(grid, alwaysShow: true)
            {
                FileBaseName = DataFiles.Invoices,
                LayoutKey = vendor ? "invoices_vendor_v2" : "invoices_customer_v2",
                StretchColumns = false,
                ShowByDefault = new[] { "Amount" },
                HideByDefault = vendor
                    ? new[]
                    {
                        "Vendor", "Vendor Code", "Customer", "Customer Code",
                        "Record Status", "Status", "Paid"
                    }
                    : new[]
                    {
                        "Customer", "Customer Code", "Vendor", "Vendor Code",
                        "Record Status", "Status", "Paid"
                    }
            };
            grid.Tag = columnSearch;
            GridLayout.Attach(grid);
            UiStyle.BindHideColumnMenu(grid);
            UiStyle.BindInvoiceGridActions(grid);

            string code = record == null ? "" : DataFiles.GetRecord(record, "Code");
            string name = record == null ? "" : DataFiles.PartyCompanyName(record);
            string company = record == null ? "" : DataFiles.PartyDba(record);
            void Load()
            {
                if (grid.IsDisposed)
                    return;
                DataFiles.FillGrid(
                    grid,
                    DataFiles.Invoices,
                    invoice => DataFiles.InvoiceMatchesParty(invoice, vendor, code, name, company));
            }

            DataFiles.DataChanged += Load;
            grid.Disposed += (_, _) => DataFiles.DataChanged -= Load;
            Load();
            return grid;
        }

        /// <summary>Titled card wrapping a field grid.</summary>
        private static CardPanel Section(string title, int height, int columns, out TableLayoutPanel grid)
        {
            var card = new CardPanel
            {
                Dock = DockStyle.Top,
                Height = height
            };
            var heading = new Label
            {
                Text = title,
                Font = Theme.SectionTitle,
                ForeColor = Theme.Navy,
                AutoSize = true,
                Location = new Point(20, 12)
            };
            grid = new TableLayoutPanel
            {
                ColumnCount = columns,
                RowCount = 1,
                Location = new Point(12, 42)
            };
            float share = 100f / Math.Max(1, columns);
            for (int i = 0; i < columns; i++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, share));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            card.Controls.Add(heading);
            card.Controls.Add(grid);
            var table = grid;
            card.Resize += (_, _) =>
            {
                table.Width = Math.Max(180, card.ClientSize.Width - 28);
                table.Height = Math.Max(40, card.ClientSize.Height - 54);
            };
            return card;
        }

        /// <summary>Caption plus text box in a table cell.</summary>
        private static TextBox PutField(
            TableLayoutPanel grid,
            int col,
            int row,
            string caption,
            int colSpan = 1,
            bool multiline = false)
        {
            while (grid.RowCount <= row)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                grid.RowCount++;
            }

            var box = new TextBox
            {
                Multiline = multiline,
                ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None
            };
            Theme.StyleField(box);
            var cell = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(8, 4, 8, 8)
            };
            var label = new Label
            {
                Text = caption,
                Dock = DockStyle.Top,
                Height = 18
            };
            Theme.StyleFieldLabel(label);
            box.Dock = multiline ? DockStyle.Fill : DockStyle.Top;
            // Single-line fields stay one row high.
            if (!multiline)
                box.Height = 28;
            cell.Controls.Add(box);
            cell.Controls.Add(label);
            grid.Controls.Add(cell, col, row);
            // Notes/address span the full identity row.
            if (colSpan > 1)
                grid.SetColumnSpan(cell, colSpan);
            return box;
        }

        /// <summary>Caption-free checkbox spanning columns.</summary>
        private static CheckBox PutCheck(TableLayoutPanel grid, int col, int row, string caption, int colSpan = 1)
        {
            while (grid.RowCount <= row)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                grid.RowCount++;
            }

            var box = new CheckBox
            {
                Text = caption,
                AutoSize = true,
                ForeColor = Theme.Ink,
                Font = Theme.Body
            };
            var cell = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(8, 4, 8, 4)
            };
            box.Location = new Point(0, 6);
            cell.Controls.Add(box);
            grid.Controls.Add(cell, col, row);
            if (colSpan > 1)
                grid.SetColumnSpan(cell, colSpan);
            return box;
        }

        /// <summary>Caption plus drop-down in a table cell.</summary>
        private static ComboBox PutCombo(TableLayoutPanel grid, int col, int row, string caption)
        {
            while (grid.RowCount <= row)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                grid.RowCount++;
            }

            var box = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Height = 28
            };
            Theme.StyleCombo(box);
            var cell = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(8, 4, 8, 8)
            };
            var label = new Label
            {
                Text = caption,
                Dock = DockStyle.Top,
                Height = 18
            };
            Theme.StyleFieldLabel(label);
            box.Dock = DockStyle.Top;
            cell.Controls.Add(box);
            cell.Controls.Add(label);
            grid.Controls.Add(cell, col, row);
            return box;
        }

        /// <summary>Type names from Admin, restoring the current Type.</summary>
        private static void FillVendorTypes(ComboBox box, string selected)
        {
            box.Items.Clear();
            foreach (var name in VendorTypes.Load())
                box.Items.Add(name);

            selected = (selected ?? "").Trim();
            // New vendors start with no Type selected.
            if (selected.Length == 0)
            {
                box.SelectedIndex = -1;
                return;
            }

            for (int i = 0; i < box.Items.Count; i++)
            {
                // Restore the stored Type ignoring case.
                if (box.Items[i] is string item &&
                    item.Equals(selected, StringComparison.OrdinalIgnoreCase))
                {
                    box.SelectedIndex = i;
                    return;
                }
            }

            box.Items.Add(selected);
            box.SelectedItem = selected;
        }
    }
}
