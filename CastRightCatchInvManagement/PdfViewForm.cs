using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CastRightCatchInvManagement
{
    /// <summary>Dedicated PDF window (WebView2). Send opens the current Outlook app with the PDF attached, or edit the source document.</summary>
    internal sealed class PdfViewForm : Form
    {
        private static readonly Dictionary<string, PdfViewForm> OpenDocs =
            new(StringComparer.OrdinalIgnoreCase);

        private static string UserDataFolder =>
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CastRightCatchInvManagement",
                "WebView2");

        private readonly WebView2 _web;
        private readonly Panel _fallback;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Button _send;
        private readonly Button _edit;
        private string _path;
        private string _id;
        private string? _kind;
        private string? _key;

        /// <summary>Open the PDF, reusing an existing window for the same stored document.</summary>
        public static void ShowDocument(
            string path,
            string? title = null,
            string? kind = null,
            string? key = null)
        {
            // Temp files can vanish after a failed save; do not open an empty viewer.
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                MessageBox.Show(
                    "The PDF could not be found.",
                    "PDF",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            string id = DocumentId(path, kind, key);
            // One window per invoice/SO so Save/Replace does not fork copies.
            if (OpenDocs.TryGetValue(id, out var existing) &&
                existing != null &&
                !existing.IsDisposed)
            {
                existing._kind ??= kind;
                existing._key ??= key;
                existing._path = Path.GetFullPath(path);
                existing.ApplyChrome(title);
                existing.NavigatePdf();
                existing.RaiseAboveOthers();
                return;
            }

            var form = new PdfViewForm(path, title, kind, key);
            OpenDocs[form._id] = form;
            form.FormClosed += (_, _) =>
            {
                // Drop the map entry only if this instance still owns it.
                if (OpenDocs.TryGetValue(form._id, out var mapped) && mapped == form)
                    OpenDocs.Remove(form._id);
            };
            form.Show();
            form.RaiseAboveOthers();
        }

        /// <summary>Stable id: stored kind+key when present, otherwise the full file path.</summary>
        private static string DocumentId(string path, string? kind, string? key)
        {
            // Database-backed PDFs keep one window even if the temp path changes.
            if (!string.IsNullOrWhiteSpace(kind) && !string.IsNullOrWhiteSpace(key))
                return kind.Trim() + ":" + key.Trim();
            return Path.GetFullPath(path);
        }

        /// <summary>Build the PDF chrome, toolbar, WebView2 host, and fallback panel.</summary>
        private PdfViewForm(string path, string? title, string? kind, string? key)
        {
            _path = Path.GetFullPath(path);
            _kind = kind;
            _key = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
            _id = DocumentId(_path, _kind, _key);

            Text = "PDF";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = true;
            MaximizeBox = true;
            ShowInTaskbar = true;
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = new SizeF(7F, 15F);
            ClientSize = new Size(980, 780);
            MinimumSize = new Size(720, 520);
            BackColor = Theme.Cream;
            Font = Theme.Body;
            ForeColor = Theme.Ink;
            // Match other CRC windows when the brand icon is present.
            if (BrandAssets.AppIcon != null)
                Icon = BrandAssets.AppIcon;

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 72,
                BackColor = Theme.Paper,
                Padding = new Padding(20, 8, 20, 0)
            };
            var gold = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 3,
                BackColor = Theme.Gold
            };
            _title = new Label
            {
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
            header.Controls.Add(_title);
            header.Controls.Add(gold);

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 56,
                BackColor = Theme.Paper,
                Padding = new Padding(12, 8, 12, 6),
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight
            };

            _send = ToolButton("Send", 88);
            Theme.StyleGoldButton(_send);
            _send.Click += (_, _) => SendPdf();

            _edit = ToolButton("Edit", 150);
            Theme.StyleNavyButton(_edit);
            _edit.Click += (_, _) => EditSource();

            toolbar.Controls.Add(_send);
            toolbar.Controls.Add(_edit);

            _web = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = Theme.Cream
            };

            _fallback = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Cream,
                Visible = false,
                Padding = new Padding(40)
            };
            var fallbackText = new Label
            {
                Name = "fallbackText",
                Dock = DockStyle.Top,
                Height = 80,
                Font = Theme.Body,
                ForeColor = Theme.Muted
            };
            var openDefault = new Button
            {
                Text = "Open in default app",
                Size = new Size(180, 34),
                Location = new Point(40, 130)
            };
            Theme.StyleNavyButton(openDefault);
            openDefault.Click += (_, _) => OpenInDefaultApp();
            _fallback.Controls.Add(openDefault);
            _fallback.Controls.Add(fallbackText);

            Controls.Add(_web);
            Controls.Add(_fallback);
            Controls.Add(toolbar);
            Controls.Add(header);

            ApplyChrome(title);
            Shown += async (_, _) =>
            {
                RaiseAboveOthers();
                await InitViewer();
                // WebView init can dispose the form if the runtime is missing.
                if (!IsDisposed)
                    RaiseAboveOthers();
            };
        }

        /// <summary>
        /// Come to the front of every window for this first appearance, then drop TopMost
        /// so other CRC windows can be used normally.
        /// </summary>
        private void RaiseAboveOthers()
        {
            // Closed during init should not try to activate.
            if (IsDisposed)
                return;

            // A minimized viewer would stay in the taskbar after Show PDF.
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;

            TopMost = true;
            Show();
            BringToFront();
            Activate();
            TopMost = false;
        }

        /// <summary>Toolbar button that keeps a usable width in the flow strip.</summary>
        private static Button ToolButton(string text, int width)
        {
            return new Button
            {
                Text = text,
                Size = new Size(width, 34),
                Margin = new Padding(0, 0, 8, 0),
                Anchor = AnchorStyles.None,
                TabStop = true
            };
        }

        /// <summary>Hide unused actions without leaving a gap in the flow strip.</summary>
        private void LayoutToolbar()
        {
            foreach (var button in new[] { _send, _edit })
                button.Margin = button.Visible ? new Padding(0, 0, 8, 0) : Padding.Empty;
        }

        /// <summary>Title, subtitle, and Edit label based on stored PDF kind.</summary>
        private void ApplyChrome(string? title)
        {
            string heading = string.IsNullOrWhiteSpace(title)
                ? Path.GetFileNameWithoutExtension(_path)
                : title.Trim();
            _title.Text = heading;
            Text = heading;

            bool stored = !string.IsNullOrWhiteSpace(_kind) && !string.IsNullOrWhiteSpace(_key);

            // Issued/received invoices open Create Invoice for edits.
            if (_kind == DataFiles.PdfKindInvoice)
            {
                _edit.Text = "Edit invoice";
                _edit.Visible = true;
                _edit.Enabled = true;
                _subtitle.Text = stored
                    ? "Edit invoice opens Create Invoice and closes this window."
                    : "Send this PDF, or edit the source document.";
            }
            // Sales-order PDFs edit on Create Sales Order, not New Sale.
            else if (_kind == DataFiles.PdfKindSalesOrder)
            {
                _edit.Text = "Edit sales order";
                _edit.Visible = true;
                bool canEdit = SalesOrderCanEdit();
                _edit.Enabled = canEdit;
                _subtitle.Text = !canEdit
                    ? "This sales order is closed and cannot be edited."
                    : stored
                        ? "Edit sales order opens Create Sales Order and closes this window."
                        : "Send this PDF, or edit the source document.";
            }
            // Both CRC purchase PDFs and stored vendor invoices edit on New Purchase.
            else if (_kind == DataFiles.PdfKindPurchase ||
                     _kind == DataFiles.PdfKindPurchaseInvoice)
            {
                _edit.Text = "Edit purchase";
                _edit.Visible = true;
                _edit.Enabled = true;
                _subtitle.Text = stored
                    ? _kind == DataFiles.PdfKindPurchaseInvoice
                        ? "Vendor invoice stored with this PO. Edit purchase opens New Purchase and closes this window."
                        : "Edit purchase opens New Purchase and closes this window."
                    : "Send this PDF, or edit the source document.";
            }
            // Sale PDFs are per-PO product lines, edited as a sales order.
            else if (_kind == DataFiles.PdfKindSale)
            {
                _edit.Text = "Edit sale";
                _edit.Visible = true;
                bool canEdit = SalesOrderCanEdit();
                _edit.Enabled = canEdit;
                _subtitle.Text = !canEdit
                    ? "This sales order is closed and cannot be edited."
                    : stored
                        ? "Edit sale opens New Sale and closes this window."
                        : "Send this PDF, or edit the source document.";
            }
            // Ad-hoc files have no source form to jump to.
            else
            {
                _edit.Visible = false;
                _edit.Enabled = true;
                _subtitle.Text = "Send this PDF.";
            }

            LayoutToolbar();
        }

        /// <summary>True when this PDF's sales rows can still be opened in Create Sales Order.</summary>
        private bool SalesOrderCanEdit()
        {
            string key = (_key ?? "").Trim();
            if (key.Length == 0)
                return true;
            var rows = _kind == DataFiles.PdfKindSale
                ? DataFiles.FindSalesByPo(key)
                : DataFiles.FindSalesBySo(key);
            return rows.Count == 0 || DataFiles.SaleCanEdit(rows[0]);
        }

        /// <summary>Create the WebView2 environment and navigate to the PDF.</summary>
        private async Task InitViewer()
        {
            try
            {
                Directory.CreateDirectory(UserDataFolder);
                var env = await CoreWebView2Environment.CreateAsync(null, UserDataFolder);
                await _web.EnsureCoreWebView2Async(env);
                _web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                _web.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = true;
                NavigatePdf();
            }
            // WebView2 runtime is optional; offer Open in default app instead of crashing.
            catch (Exception ex)
            {
                ShowFallback(
                    "This computer needs the Microsoft Edge WebView2 Runtime to show PDFs in the app.\n" +
                    ex.Message);
            }
        }

        /// <summary>Load the current file path into WebView2 once the core is ready.</summary>
        private void NavigatePdf()
        {
            // InitViewer has not finished yet; Shown will navigate after EnsureCoreWebView2.
            if (_web.CoreWebView2 == null)
                return;

            string uri = new Uri(_path).AbsoluteUri;
            _web.CoreWebView2.Navigate(uri);
        }

        /// <summary>Hide WebView2 and explain how to open the PDF outside the app.</summary>
        private void ShowFallback(string message)
        {
            _web.Visible = false;
            _fallback.Visible = true;
            _fallback.BringToFront();
            // The fallback label is looked up by name so markup can stay in the constructor.
            if (_fallback.Controls["fallbackText"] is Label label)
                label.Text = message;
        }

        /// <summary>Open the current Outlook app with this PDF attached so the user can finish and Send.</summary>
        private void SendPdf()
        {
            _send.Enabled = false;
            bool ok;
            string error;
            try
            {
                var files = new List<(string Path, string? DisplayName)> { (_path, _title.Text) };
                var draft = InvoiceSendDraft();
                (ok, error) = WaitForm.Run(this, "Opening Outlook…", () =>
                {
                    bool opened;
                    string err;
                    if (!string.IsNullOrWhiteSpace(draft.Html))
                        opened = OutlookMail.TryCompose(
                            files,
                            draft.Subject,
                            draft.Html,
                            draft.Plain,
                            out err);
                    else
                        opened = OutlookMail.TryCompose(_path, _title.Text, _kind, _key, out err);
                    return (opened, err);
                });
            }
            catch
            {
                ToastAlert.Error(this, "Failed to open Outlook.");
                return;
            }
            finally
            {
                if (!_send.IsDisposed)
                    _send.Enabled = true;
            }

            if (!ok)
                ToastAlert.Error(this, error);
        }

        /// <summary>Gold Star subject and HTML body for an invoice PDF; empty for other documents.</summary>
        private InvoiceMail.Draft InvoiceSendDraft()
        {
            if (_kind != DataFiles.PdfKindInvoice)
                return default;
            var invoice = DataFiles.FindInvoice(_key);
            if (invoice == null)
                return default;
            return InvoiceMail.Build(new[] { invoice });
        }

        /// <summary>Open the matching edit page with this document loaded, then close the viewer.</summary>
        private void EditSource()
        {
            string table = TableForKind(_kind);
            if (table.Length > 0 && !DataAccess.CanMutate(table))
            {
                MessageBox.Show(
                    "This account can only view that document.",
                    _edit.Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            string key = (_key ?? "").Trim();
            bool opened = false;
            if (_kind == DataFiles.PdfKindInvoice)
            {
                var invoice = DataFiles.FindInvoiceByNumber(key);
                if (invoice == null)
                {
                    ToastAlert.Error(this, "No invoice was found for this PDF.");
                    return;
                }

                InvoicePdf.OpenEdit(invoice);
                opened = true;
            }
            else if (_kind == DataFiles.PdfKindSalesOrder)
            {
                var rows = DataFiles.FindSalesBySo(key);
                if (rows.Count == 0)
                {
                    ToastAlert.Error(this, "No sales order was found for this PDF.");
                    return;
                }

                if (!DataFiles.SaleCanEdit(rows[0]))
                {
                    ToastAlert.Error(this, "This sales order is closed and cannot be edited.");
                    return;
                }

                SalesOrder.OpenEdit(rows[0]);
                opened = true;
            }
            else if (_kind == DataFiles.PdfKindPurchase ||
                     _kind == DataFiles.PdfKindPurchaseInvoice)
            {
                var rows = DataFiles.FindPurchasesByPo(key);
                if (rows.Count == 0)
                {
                    ToastAlert.Error(this, "No purchase was found for this PDF.");
                    return;
                }

                AddPurchase.OpenEdit(rows[0]);
                opened = true;
            }
            else if (_kind == DataFiles.PdfKindSale)
            {
                var rows = DataFiles.FindSalesByPo(key);
                if (rows.Count == 0)
                {
                    ToastAlert.Error(this, "No sale was found for this PDF.");
                    return;
                }

                if (!DataFiles.SaleCanEdit(rows[0]))
                {
                    ToastAlert.Error(this, "This sales order is closed and cannot be edited.");
                    return;
                }

                SalesOrder.OpenEdit(rows[0]);
                opened = true;
            }

            if (opened)
                Close();
        }

        /// <summary>Inventory table this stored PDF kind is edited from, or empty when there is none.</summary>
        private static string TableForKind(string? kind)
        {
            if (kind == DataFiles.PdfKindInvoice)
                return DataFiles.Invoices;
            if (kind == DataFiles.PdfKindSalesOrder || kind == DataFiles.PdfKindSale)
                return DataFiles.Sales;
            if (kind == DataFiles.PdfKindPurchase || kind == DataFiles.PdfKindPurchaseInvoice)
                return DataFiles.PurchaseSales;
            return "";
        }

        /// <summary>Shell-open the file when WebView2 cannot display or print it.</summary>
        private void OpenInDefaultApp()
        {
            // Missing temp path would only flash a Windows error dialog.
            if (!File.Exists(_path))
                return;

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _path,
                UseShellExecute = true
            });
        }
    }
}
