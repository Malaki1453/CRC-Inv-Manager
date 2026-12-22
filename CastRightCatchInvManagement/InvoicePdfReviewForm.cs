using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CastRightCatchInvManagement
{
    /// <summary>
    /// Downloads selected invoice PDFs on a worker, shows them in one viewer, then
    /// attaches those same files to Outlook after Accept.
    /// </summary>
    internal sealed class InvoicePdfReviewForm : Form
    {
        private static InvoicePdfReviewForm? Current;

        private static string UserDataFolder =>
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CastRightCatchInvManagement",
                "WebView2-InvoiceReview");

        private readonly List<Dictionary<string, string>> _invoices;
        private readonly List<PreparedPdf> _files = new();
        private readonly ListBox _list;
        private readonly WebView2 _web;
        private readonly Panel _overlay;
        private readonly Label _status;
        private readonly WaitSpinner _spinner;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly Button _prev;
        private readonly Button _next;
        private readonly Button _accept;
        private readonly string _folder;
        private volatile bool _cancel;

        /// <summary>Open a review window for the selected invoices. Replaces an existing review window.</summary>
        public static void ShowFor(IWin32Window? owner, List<Dictionary<string, string>> invoices)
        {
            if (invoices.Count == 0)
                return;
            if (Current != null && !Current.IsDisposed)
                Current.Close();

            var form = new InvoicePdfReviewForm(invoices);
            Current = form;
            form.FormClosed += (_, _) =>
            {
                if (Current == form)
                    Current = null;
            };
            form.Show();
            form.RaiseAboveOthers();
        }

        private InvoicePdfReviewForm(List<Dictionary<string, string>> invoices)
        {
            _invoices = invoices;
            _folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CastRightCatchInvManagement",
                "PdfSend",
                "review-" + Guid.NewGuid().ToString("N")[..8]);

            Text = "Review invoices";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = true;
            MaximizeBox = true;
            ShowInTaskbar = true;
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = new SizeF(7F, 15F);
            ClientSize = new Size(1080, 780);
            MinimumSize = new Size(780, 520);
            BackColor = Theme.Cream;
            Font = Theme.Body;
            ForeColor = Theme.Ink;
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
                TextAlign = ContentAlignment.BottomLeft,
                Text = invoices.Count == 1 ? "Review invoice" : "Review invoices"
            };
            _subtitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 22,
                Font = Theme.Small,
                ForeColor = Theme.Muted,
                TextAlign = ContentAlignment.TopLeft,
                Text = "Review each invoice, then Accept to attach them to an email."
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
            _prev = ToolButton("Previous", 100);
            Theme.StyleNavyButton(_prev);
            _prev.Click += (_, _) => MoveSelection(-1);
            _next = ToolButton("Next", 88);
            Theme.StyleNavyButton(_next);
            _next.Click += (_, _) => MoveSelection(1);
            _accept = ToolButton("Accept", 100);
            Theme.StyleGoldButton(_accept);
            _accept.Enabled = false;
            _accept.Click += (_, _) => AcceptAndEmail();
            toolbar.Controls.Add(_prev);
            toolbar.Controls.Add(_next);
            toolbar.Controls.Add(_accept);

            _list = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Paper,
                ForeColor = Theme.Ink,
                Font = Theme.Body,
                IntegralHeight = false
            };
            _list.SelectedIndexChanged += (_, _) => ShowSelectedPdf();
            var listHost = new Panel
            {
                Dock = DockStyle.Left,
                Width = 220,
                BackColor = Theme.Paper,
                Padding = new Padding(0, 0, 1, 0)
            };
            var listEdge = new Panel
            {
                Dock = DockStyle.Right,
                Width = 3,
                BackColor = Theme.Gold
            };
            listHost.Controls.Add(_list);
            listHost.Controls.Add(listEdge);

            _web = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = Theme.Cream
            };

            _spinner = new WaitSpinner
            {
                Size = new Size(48, 48)
            };
            _status = new Label
            {
                AutoSize = false,
                Size = new Size(420, 56),
                Font = Theme.Body,
                ForeColor = Theme.GoldLight,
                TextAlign = ContentAlignment.MiddleCenter,
                Text = "Downloading PDFs…"
            };
            _overlay = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.NavyDark
            };
            var overlayGold = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 3,
                BackColor = Theme.Gold
            };
            _overlay.Controls.Add(_status);
            _overlay.Controls.Add(_spinner);
            _overlay.Controls.Add(overlayGold);
            _overlay.Resize += (_, _) => CenterOverlay();

            var body = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Cream
            };
            body.Controls.Add(_web);
            body.Controls.Add(listHost);
            body.Controls.Add(_overlay);
            _overlay.BringToFront();

            Controls.Add(body);
            Controls.Add(toolbar);
            Controls.Add(header);

            FormClosed += (_, _) => _cancel = true;
            Shown += async (_, _) =>
            {
                RaiseAboveOthers();
                CenterOverlay();
                await PrepareAsync();
            };
        }

        /// <summary>Download each PDF, rename it, then open the viewer.</summary>
        private async Task PrepareAsync()
        {
            List<string> missing = new();
            try
            {
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(_folder);
                    int total = _invoices.Count;
                    for (int i = 0; i < total; i++)
                    {
                        if (_cancel)
                            return;
                        string number = DataFiles.GetRecord(_invoices[i], "Invoice #").Trim();
                        if (number.Length == 0)
                        {
                            missing.Add("(blank)");
                            continue;
                        }

                        string label = "invoice " + number;
                        SetStatus("Downloading " + label + " (" + (i + 1) + " of " + total + ")…");
                        byte[]? bytes = DataFiles.TryLoadStoredPdfBytes(DataFiles.PdfKindInvoice, number);
                        if (bytes == null || bytes.Length == 0)
                        {
                            missing.Add(number);
                            continue;
                        }

                        SetStatus("Renaming " + label + " (" + (i + 1) + " of " + total + ")…");
                        string fileName = SafeFileName("Invoice " + number + ".pdf");
                        string dest = Path.Combine(_folder, fileName);
                        File.WriteAllBytes(dest, bytes);
                        lock (_files)
                        {
                            _files.Add(new PreparedPdf(number, dest, "Invoice " + number));
                        }
                    }
                });
            }
            catch
            {
                if (!IsDisposed)
                    ToastAlert.Error(this, "Failed to load those invoice PDFs.");
                Close();
                return;
            }

            if (IsDisposed || _cancel)
                return;
            if (_files.Count == 0)
            {
                ToastAlert.Error(this, missing.Count == 1
                    ? "No stored PDF was found for invoice " + missing[0] + "."
                    : "No stored PDFs were found for those invoices.");
                Close();
                return;
            }

            SetStatus("Setting up the viewer…");
            await InitViewer();
            if (IsDisposed || _cancel)
                return;

            foreach (var file in _files)
                _list.Items.Add(file.Title);
            _list.SelectedIndex = 0;
            _accept.Enabled = true;
            _overlay.Visible = false;
            if (missing.Count > 0)
            {
                _subtitle.Text = "Could not load invoice " + string.Join(", ", missing) + ".";
                ToastAlert.Error(this, _subtitle.Text);
            }

            ShowSelectedPdf();
            RaiseAboveOthers();
        }

        /// <summary>Create WebView2 and leave it ready for the first PDF.</summary>
        private async Task InitViewer()
        {
            try
            {
                Directory.CreateDirectory(UserDataFolder);
                var env = await CoreWebView2Environment.CreateAsync(null, UserDataFolder);
                await _web.EnsureCoreWebView2Async(env);
                _web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                _web.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = true;
            }
            catch
            {
                // Viewer failed; Accept can still attach the downloaded files.
            }
        }

        /// <summary>Show the PDF for the highlighted list row.</summary>
        private void ShowSelectedPdf()
        {
            int index = _list.SelectedIndex;
            if (index < 0 || index >= _files.Count)
                return;
            var file = _files[index];
            _title.Text = file.Title;
            Text = file.Title;
            _prev.Enabled = index > 0;
            _next.Enabled = index < _files.Count - 1;
            if (_web.CoreWebView2 == null || !File.Exists(file.Path))
                return;
            _web.CoreWebView2.Navigate(new Uri(file.Path).AbsoluteUri);
        }

        /// <summary>Move the list highlight by one invoice.</summary>
        private void MoveSelection(int delta)
        {
            int index = _list.SelectedIndex + delta;
            if (index < 0 || index >= _list.Items.Count)
                return;
            _list.SelectedIndex = index;
        }

        /// <summary>Attach the already-downloaded PDFs to Outlook. Do not download again.</summary>
        private async void AcceptAndEmail()
        {
            if (_files.Count == 0)
                return;
            _accept.Enabled = false;
            _overlay.Visible = true;
            _overlay.BringToFront();
            SetStatus("Opening Outlook…");
            CenterOverlay();

            var files = new List<(string Path, string? DisplayName)>();
            var attached = new List<Dictionary<string, string>>();
            foreach (var file in _files)
            {
                files.Add((file.Path, file.Title + ".pdf"));
                foreach (var row in _invoices)
                {
                    if (DataFiles.GetRecord(row, "Invoice #").Trim()
                        .Equals(file.Number, StringComparison.OrdinalIgnoreCase))
                    {
                        attached.Add(row);
                        break;
                    }
                }
            }

            var draft = InvoiceMail.Build(attached);

            bool ok = false;
            string error = "";
            try
            {
                (ok, error) = await Task.Run(() =>
                {
                    bool opened = OutlookMail.TryCompose(
                        files,
                        draft.Subject,
                        draft.Html,
                        draft.Plain,
                        out string err);
                    return (opened, err);
                });
            }
            catch
            {
                ok = false;
                error = "Failed to open Outlook.";
            }

            if (IsDisposed)
                return;
            _overlay.Visible = false;
            _accept.Enabled = true;
            if (!ok)
            {
                ToastAlert.Error(this, error.Length > 0 ? error : "Failed to open Outlook.");
                return;
            }

            Close();
        }

        /// <summary>Status line on the overlay; safe from the download worker.</summary>
        private void SetStatus(string text)
        {
            if (IsDisposed)
                return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(() => SetStatus(text));
                }
                catch
                {
                }
                return;
            }

            _status.Text = text;
            _status.Refresh();
        }

        /// <summary>Keep the spinner and status in the middle of the overlay.</summary>
        private void CenterOverlay()
        {
            int midX = Math.Max(0, (_overlay.ClientSize.Width - _spinner.Width) / 2);
            int midY = Math.Max(24, (_overlay.ClientSize.Height - 120) / 2);
            _spinner.Location = new Point(midX, midY);
            _status.Location = new Point(
                Math.Max(12, (_overlay.ClientSize.Width - _status.Width) / 2),
                _spinner.Bottom + 16);
        }

        /// <summary>Come to the front once, then drop TopMost so other CRC windows stay usable.</summary>
        private void RaiseAboveOthers()
        {
            if (IsDisposed)
                return;
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            TopMost = true;
            Show();
            BringToFront();
            Activate();
            TopMost = false;
        }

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

        private static string SafeFileName(string name)
        {
            string text = name.Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
                text = text.Replace(c, '-');
            return text.Trim(' ', '.');
        }

        private sealed record PreparedPdf(string Number, string Path, string Title);
    }
}
