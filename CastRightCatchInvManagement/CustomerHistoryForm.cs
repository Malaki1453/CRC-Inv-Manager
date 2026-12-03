namespace CastRightCatchInvManagement
{
    /// <summary>Customer or vendor history: identity plus tabs for description, sales or purchases, invoices, and bank transactions.</summary>
    internal sealed class CustomerHistoryForm : Form
    {
        /// <summary>Open customer identity and sales/bank history as a modal dialog.</summary>
        public static void ShowFor(IWin32Window? owner, Dictionary<string, string> customer) =>
            Show(owner, customer, vendor: false);

        /// <summary>Open vendor identity and purchase/bank history as a modal dialog.</summary>
        public static void ShowVendor(IWin32Window? owner, Dictionary<string, string> vendor) =>
            Show(owner, vendor, vendor: true);

        /// <summary>Show the history form owned by the caller when one is provided.</summary>
        private static void Show(IWin32Window? owner, Dictionary<string, string> record, bool vendor)
        {
            using var form = new CustomerHistoryForm(record, vendor);
            // Keep the dialog on top of Customers/Vendors when opened from a grid.
            if (owner != null)
                form.ShowDialog(owner);
            // No owner when opened from a context that is not a window.
            else
                form.ShowDialog();
        }

        private readonly Dictionary<string, string> _record;
        private readonly bool _vendor;

        /// <summary>Build identity, notes, and history tabs for this customer or vendor.</summary>
        private CustomerHistoryForm(Dictionary<string, string> customer, bool vendor)
        {
            _record = new Dictionary<string, string>(customer);
            _vendor = vendor;
            string name = DataFiles.PartyDocumentName(customer);
            string code = DataFiles.GetRecord(customer, "Code");
            string company = DataFiles.PartyDba(customer);
            string notes = DataFiles.GetRecordAny(customer, "Description", "Notes");
            string contact = DataFiles.GetRecord(customer, "Contact Name");

            string kind = vendor ? "Vendor" : "Customer";
            Text = name.Length > 0 ? name : kind + " history";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = true;
            MaximizeBox = true;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = new SizeF(7F, 15F);
            ClientSize = new Size(820, 860);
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
                Height = 78,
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
                Text = name.Length > 0 ? name : kind,
                Dock = DockStyle.Top,
                Height = 38,
                Font = Theme.PageTitle,
                ForeColor = Theme.Navy,
                TextAlign = ContentAlignment.BottomLeft
            };
            var subtitleParts = new List<string>();
            // DBA is extra context only when the title does not already include it.
            if (company.Length > 0 &&
                name.IndexOf(company, StringComparison.OrdinalIgnoreCase) < 0)
                subtitleParts.Add(company);
            // Code helps staff find the same row in the lookup grid.
            if (code.Length > 0)
                subtitleParts.Add(code);
            // Contact name is useful when the company name is the title.
            if (contact.Length > 0)
                subtitleParts.Add(contact);
            var subtitle = new Label
            {
                Text = subtitleParts.Count > 0 ? string.Join("  ·  ", subtitleParts) : kind + " history",
                Dock = DockStyle.Top,
                Height = 24,
                Font = Theme.Small,
                ForeColor = Theme.Muted,
                TextAlign = ContentAlignment.TopLeft
            };
            header.Controls.Add(subtitle);
            header.Controls.Add(title);
            header.Controls.Add(gold);

            var close = new Button
            {
                Text = "Close",
                DialogResult = DialogResult.OK,
                Size = new Size(110, 34)
            };
            Theme.StyleNavyButton(close);
            AcceptButton = close;
            CancelButton = close;
            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 60,
                BackColor = Theme.Paper
            };
            footer.Paint += (_, e) =>
            {
                using var line = new SolidBrush(Theme.Gold);
                e.Graphics.FillRectangle(line, 0, 0, footer.Width, 2);
            };
            var edit = new Button
            {
                Text = vendor ? "Edit vendor" : "Edit customer",
                Size = new Size(140, 34)
            };
            Theme.StyleGoldButton(edit);
            edit.Click += (_, _) => EditParty();
            footer.Controls.Add(close);
            footer.Controls.Add(edit);
            footer.Resize += (_, _) =>
            {
                close.Location = new Point(Math.Max(20, footer.Width - 130), 13);
                edit.Location = new Point(20, 13);
            };

            var notesBox = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                ReadOnly = true,
                Dock = DockStyle.Fill,
                Text = notes
            };
            Theme.StyleField(notesBox);
            notesBox.BackColor = Theme.Paper;

            var history = PartyEditForm.BuildHistoryCard(vendor, customer, notesBox);
            var identity = BuildIdentityCard(vendor, customer);
            var banking = BuildBankingCard(vendor, customer);

            var topHost = new Panel
            {
                Dock = DockStyle.Top,
                Height = identity.Height + banking.Height + 36,
                BackColor = Theme.Cream,
                Padding = new Padding(20, 16, 20, 12)
            };
            banking.Dock = DockStyle.Bottom;
            identity.Dock = DockStyle.Fill;
            topHost.Controls.Add(identity);
            topHost.Controls.Add(banking);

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

        /// <summary>Open New Customer or New Vendor with this row, then close history if the account can edit.</summary>
        private void EditParty()
        {
            string table = _vendor ? DataFiles.Vendors : DataFiles.Customers;
            if (_vendor)
                AddVendor.OpenEdit(_record);
            else
                AddCustomer.OpenEdit(_record);
            if (DataAccess.CanMutate(table))
                Close();
        }

        /// <summary>Read-only identity fields: vendor layout is shorter, customer includes address.</summary>
        private static CardPanel BuildIdentityCard(bool vendor, Dictionary<string, string> record)
        {
            var card = new CardPanel
            {
                Height = vendor ? 200 : 340,
                Padding = new Padding(12, 10, 12, 10)
            };
            var heading = new Label
            {
                Text = "Identity",
                Font = Theme.SectionTitle,
                ForeColor = Theme.Navy,
                AutoSize = true,
                Location = new Point(20, 10)
            };
            var grid = new TableLayoutPanel
            {
                ColumnCount = 4,
                RowCount = vendor ? 2 : 4,
                Location = new Point(12, 40),
                Dock = DockStyle.None
            };
            for (int i = 0; i < 4; i++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

            PutReadout(grid, 0, 0, "CODE", DataFiles.GetRecord(record, "Code"));
            PutReadout(grid, 1, 0, "COMPANY", DataFiles.PartyCompanyName(record));
            PutReadout(grid, 2, 0, "DBA", DataFiles.PartyDba(record));
            PutReadout(grid, 3, 0, "PHONE", DataFiles.GetRecord(record, "Phone"));

            // Vendor identity has type/terms/current balance instead of email/address.
            if (vendor)
            {
                PutReadout(grid, 0, 1, "TERMS", DataFiles.GetRecord(record, "Terms"));
                PutReadout(grid, 1, 1, "TYPE", DataFiles.GetRecord(record, "Type"));
                PutReadout(grid, 2, 1, "CONTACT NAME", DataFiles.GetRecord(record, "Contact Name"));
                PutReadout(grid, 3, 1, "CURRENT BALANCE", MoneyFormat.Display(DataFiles.VendorCurrentBalance(record)));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            }
            // Customer identity includes credit, established date, and a full-width address.
            else
            {
                PutReadout(grid, 0, 1, "CONTACT NAME", DataFiles.GetRecord(record, "Contact Name"));
                PutReadout(grid, 1, 1, "EMAIL", DataFiles.GetRecord(record, "Email"));
                PutReadout(grid, 2, 1, "TERMS", DataFiles.GetRecord(record, "Terms"));
                string credit = DataFiles.GetRecord(record, "Credit Limit");
                if (credit.Trim().Length == 0)
                    credit = DataFiles.GetRecord(record, "Amount");
                PutReadout(grid, 3, 1, "CREDIT LIMIT", MoneyFormat.Display(credit));
                PutReadout(grid, 0, 2, "CURRENT BALANCE", MoneyFormat.Display(DataFiles.CustomerCurrentBalance(record)));
                PutReadout(grid, 1, 2, "ESTABLISHED", DataFiles.GetRecord(record, "Established"));
                PutReadout(grid, 0, 3, "BILLING ADDRESS", DataFiles.CustomerBillingAddress(record), colSpan: 2);
                PutReadout(grid, 2, 3, "WAREHOUSES", DataFiles.CustomerWarehouseDisplay(record), colSpan: 2);
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            }

            card.Controls.Add(heading);
            card.Controls.Add(grid);
            card.Resize += (_, _) =>
            {
                grid.Width = Math.Max(180, card.ClientSize.Width - 28);
                grid.Height = Math.Max(40, card.ClientSize.Height - 52);
            };
            return card;
        }

        /// <summary>Routing, last-4, and named bank accounts used later when matching payments.</summary>
        private static CardPanel BuildBankingCard(bool vendor, Dictionary<string, string> record)
        {
            string table = vendor ? DataFiles.Vendors : DataFiles.Customers;
            var card = new CardPanel
            {
                Height = 148,
                Padding = new Padding(12, 10, 12, 10)
            };
            var heading = new Label
            {
                Text = "Banking",
                Font = Theme.SectionTitle,
                ForeColor = Theme.Navy,
                AutoSize = true,
                Location = new Point(20, 10)
            };
            var grid = new TableLayoutPanel
            {
                ColumnCount = 4,
                RowCount = 2,
                Location = new Point(12, 40),
                Dock = DockStyle.None
            };
            for (int i = 0; i < 4; i++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

            bool showRouting = !DataAccess.IsColumnHidden(table, DataFiles.RoutingNumber);
            bool showAccount = !DataAccess.IsColumnHidden(table, DataFiles.AccountNumber);
            int col = 0;
            if (showRouting)
            {
                PutReadout(grid, col, 0, "ROUTING NUMBER", DataFiles.GetRecord(record, DataFiles.RoutingNumber));
                col++;
            }

            if (showAccount)
            {
                PutReadout(
                    grid,
                    col,
                    0,
                    "ACCOUNT NUMBER",
                    DataFiles.MaskAccountNumber(DataFiles.GetRecord(record, DataFiles.AccountNumber)));
            }

            PutReadout(
                grid,
                0,
                1,
                "BANK ACCOUNTS",
                DataFiles.PartyBankAccountDisplay(record),
                colSpan: 4);

            card.Controls.Add(heading);
            card.Controls.Add(grid);
            card.Resize += (_, _) =>
            {
                grid.Width = Math.Max(180, card.ClientSize.Width - 28);
                grid.Height = Math.Max(40, card.ClientSize.Height - 52);
            };
            return card;
        }

        /// <summary>Caption plus value cell; colSpan stretches Address across the row.</summary>
        private static void PutReadout(
            TableLayoutPanel grid,
            int col,
            int row,
            string caption,
            string value,
            int colSpan = 1)
        {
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
            var box = new Label
            {
                Text = Display(value),
                Dock = DockStyle.Fill,
                Font = Theme.BodyBold,
                ForeColor = Theme.Navy,
                AutoEllipsis = true
            };
            cell.Controls.Add(box);
            cell.Controls.Add(label);
            grid.Controls.Add(cell, col, row);
            // Address (and similar) should span the whole identity row.
            if (colSpan > 1)
                grid.SetColumnSpan(cell, colSpan);
        }

        /// <summary>Show an em dash when the field was never filled in.</summary>
        private static string Display(string value) =>
            string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();
    }
}
