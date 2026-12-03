namespace CastRightCatchInvManagement
{
    /// <summary>Compose To / subject / body and send the PDF through Admin SMTP (not Outlook).</summary>
    internal sealed class SendMailForm : Form
    {
        private readonly string _pdfPath;
        private readonly string? _kind;
        private readonly string? _key;
        private readonly TextBox _to;
        private readonly TextBox _subject;
        private readonly TextBox _body;
        private readonly Button _send;

        public SendMailForm(string pdfPath, string? title, string? kind, string? key)
        {
            _pdfPath = pdfPath;
            _kind = kind;
            _key = key;

            string fileName = Path.GetFileName(pdfPath);
            string subject = (title ?? "").Trim();
            if (subject.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                subject = subject[..^4];
            if (subject.Length == 0)
                subject = Path.GetFileNameWithoutExtension(fileName);

            Text = "Send";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ClientSize = new Size(520, 420);
            BackColor = Theme.Cream;
            Font = Theme.Body;

            var toLbl = new Label { Text = "TO", Location = new Point(24, 16), AutoSize = true };
            Theme.StyleFieldLabel(toLbl);
            _to = new TextBox
            {
                Location = new Point(24, 34),
                Size = new Size(472, 26),
                Text = SuggestTo(kind, key)
            };
            Theme.StyleField(_to);

            var subLbl = new Label { Text = "SUBJECT", Location = new Point(24, 72), AutoSize = true };
            Theme.StyleFieldLabel(subLbl);
            _subject = new TextBox
            {
                Location = new Point(24, 90),
                Size = new Size(472, 26),
                Text = subject
            };
            Theme.StyleField(_subject);

            var bodyLbl = new Label { Text = "MESSAGE", Location = new Point(24, 128), AutoSize = true };
            Theme.StyleFieldLabel(bodyLbl);
            _body = new TextBox
            {
                Location = new Point(24, 146),
                Size = new Size(472, 168),
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                AcceptsReturn = true
            };
            Theme.StyleField(_body);

            var attached = new Label
            {
                Text = "Attached: " + fileName,
                Location = new Point(24, 324),
                Size = new Size(472, 20),
                ForeColor = Theme.Muted,
                Font = Theme.Small
            };

            _send = new Button
            {
                Text = "Send",
                Size = new Size(90, 32),
                Location = new Point(310, 360)
            };
            Theme.StyleGoldButton(_send);
            _send.Click += (_, _) => SendNow();

            var cancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Size = new Size(90, 32),
                Location = new Point(406, 360)
            };
            Theme.StyleOutlineButton(cancel);

            AcceptButton = _send;
            CancelButton = cancel;
            Controls.Add(toLbl);
            Controls.Add(_to);
            Controls.Add(subLbl);
            Controls.Add(_subject);
            Controls.Add(bodyLbl);
            Controls.Add(_body);
            Controls.Add(attached);
            Controls.Add(_send);
            Controls.Add(cancel);
        }

        /// <summary>Customer or vendor email on an invoice, when we have one.</summary>
        private static string SuggestTo(string? kind, string? key)
        {
            if (kind == null ||
                key == null ||
                !kind.Equals(DataFiles.PdfKindInvoice, StringComparison.OrdinalIgnoreCase))
                return "";
            var invoice = DataFiles.FindInvoiceByNumber(key);
            if (invoice == null)
                return "";
            string type = DataFiles.GetRecord(invoice, "Type");
            string party = type.Equals("Received", StringComparison.OrdinalIgnoreCase)
                ? DataFiles.GetRecord(invoice, "Vendor")
                : DataFiles.GetRecord(invoice, "Customer");
            if (party.Trim().Length == 0)
                return "";
            string table = type.Equals("Received", StringComparison.OrdinalIgnoreCase)
                ? DataFiles.Vendors
                : DataFiles.Customers;
            foreach (var row in DataFiles.ReadRecords(table))
            {
                if (DataFiles.GetRecord(row, "Name").Equals(party, StringComparison.OrdinalIgnoreCase) ||
                    DataFiles.GetRecord(row, "Company").Equals(party, StringComparison.OrdinalIgnoreCase) ||
                    DataFiles.GetRecord(row, "Customer").Equals(party, StringComparison.OrdinalIgnoreCase) ||
                    DataFiles.GetRecord(row, "Vendor").Equals(party, StringComparison.OrdinalIgnoreCase))
                    return DataFiles.GetRecord(row, "Email").Trim();
            }

            return "";
        }

        private void SendNow()
        {
            _send.Enabled = false;
            UseWaitCursor = true;
            try
            {
                if (!Mailer.TrySend(_to.Text, _subject.Text, _body.Text, _pdfPath, out string error))
                {
                    MessageBox.Show(error, "Send", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (_kind != null &&
                    _kind.Equals(DataFiles.PdfKindInvoice, StringComparison.OrdinalIgnoreCase))
                    DataFiles.MarkInvoiceSent(_key);
                DialogResult = DialogResult.OK;
            }
            finally
            {
                UseWaitCursor = false;
                _send.Enabled = true;
            }
        }
    }
}
