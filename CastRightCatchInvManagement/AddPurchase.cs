using System.Globalization;

namespace CastRightCatchInvManagement
{
    /// <summary>
    /// New Purchase: one PO header and multiple product lines, like Create Invoice.
    /// Vendor code/name and item code fill the rest. Saves one purchases row per line.
    /// Incoming vendor invoices import here; they do not become invoices.
    /// </summary>
    public partial class AddPurchase : Form, INavigationPage
    {
        private readonly List<PurchaseLineRow> _lines = new();
        private readonly HashSet<string> _loadedItems = new(StringComparer.OrdinalIgnoreCase);

        private TextBox _po = null!;
        private TextBox _vendor = null!;
        private TextBox _vendorName = null!;
        private TextBox _location = null!;

        private DateTimePicker _agreement = null!;
        private DateTimePicker _expectedShip = null!;
        private DateTimePicker _vendorDue = null!;
        private DateTimePicker _ship = null!;
        private DateTimePicker _arrival = null!;
        private TextBox _forwarder = null!;
        private TextBox _logistics = null!;
        private ComboBox _status = null!;
        private TextBox _freightCo = null!;
        private ComboBox _freightTerms = null!;
        private TextBox _overhead = null!;
        private TextBox _freight = null!;
        private TextBox _forwarderLb = null!;
        private OtherChargesEditor _otherCharges = null!;
        private CardPanel _headerCard = null!;
        private Panel _overheadHost = null!;
        private Panel _freightLbHost = null!;
        private Panel _forwarderLbHost = null!;
        private Panel _lineHost = null!;
        private Label _modeLabel = null!;
        private Label _totalVolume = null!;
        private Label _totalCost = null!;
        private Button _save = null!;
        private Button _another = null!;
        private List<LookupSuggest.Hit> _vendorHits = new();
        private List<LookupSuggest.Hit> _forwarderHits = new();
        private List<LookupSuggest.Hit> _logisticsHits = new();
        private List<LookupSuggest.Hit> _freightHits = new();
        private List<LookupSuggest.Hit> _warehouseHits = new();
        private List<LookupSuggest.Hit> _itemHits = new();
        private LookupSuggest? _vendorCodeSuggest;
        private LookupSuggest? _vendorNameSuggest;
        private LookupSuggest? _forwarderSuggest;
        private LookupSuggest? _logisticsSuggest;
        private LookupSuggest? _freightSuggest;
        private LookupSuggest? _warehouseSuggest;
        private bool _editing;
        private string _editPo = "";
        private byte[]? _importPdf;
        private string _importName = "";

        /// <summary>Purchases row queued by OpenEdit until this page is shown.</summary>
        internal static Dictionary<string, string>? PendingEdit { get; set; }
        /// <summary>Parsed vendor invoice queued by OpenImport until this page is shown.</summary>
        internal static PurchaseInvoiceDraft? PendingImport { get; set; }
        /// <summary>True when OpenNew should wipe the last draft on the next show.</summary>
        internal static bool StartNew { get; set; }

        /// <summary>Build the New Purchase page and start on a blank PO.</summary>
        public AddPurchase()
        {
            InitializeComponent();
            BuildUi();
        }

        /// <summary>Open this page as a blank purchase. Assigns the next PO #.</summary>
        public static void OpenNew()
        {
            // View-only accounts cannot insert purchase rows.
            if (!DataAccess.CanMutate(DataFiles.PurchaseSales))
            {
                MessageBox.Show("This account can only view purchases.", "New Purchase",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            PendingEdit = null;
            PendingImport = null;
            StartNew = true;
            Navigator.GoTo(AppPage.AddPurchase);
        }

        /// <summary>Open this page with every product on that PO loaded for edit.</summary>
        public static void OpenEdit(Dictionary<string, string> record)
        {
            // View-only accounts cannot update purchase rows.
            if (!DataAccess.CanMutate(DataFiles.PurchaseSales))
            {
                MessageBox.Show("This account can only view purchases.", "Edit Product",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            PendingImport = null;
            PendingEdit = record;
            StartNew = false;
            Navigator.GoTo(AppPage.AddPurchase);
        }

        /// <summary>Pick an invoice PDF and send incoming files here, outgoing files to Create Invoice.</summary>
        public static void OpenImport() =>
            PurchaseInvoiceImport.RoutePicked(Form.ActiveForm);

        /// <summary>Queue a vendor-invoice PDF on New Purchase after the user already confirmed it.</summary>
        internal static void QueueImport(PurchaseInvoiceDraft draft)
        {
            if (!DataAccess.CanMutate(DataFiles.PurchaseSales))
            {
                MessageBox.Show(
                    "This account can only view purchases.",
                    "Import Invoice PDF",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            PendingEdit = null;
            StartNew = false;
            PendingImport = draft;
            Navigator.GoTo(AppPage.AddPurchase);
        }

        /// <summary>Apply a queued new/edit request, or keep a blank PO ready to type.</summary>
        public void HighlightCurrentPage()
        {
            LoadLookups();
            // OpenEdit queued a purchases row to load.
            if (PendingEdit != null)
            {
                var record = PendingEdit;
                PendingEdit = null;
                PendingImport = null;
                StartNew = false;
                LoadOrder(record);
                return;
            }

            // OpenImport queued a parsed vendor invoice for review on this page.
            if (PendingImport != null)
            {
                var draft = PendingImport;
                PendingImport = null;
                StartNew = false;
                ApplyImport(draft);
                return;
            }

            // OpenNew asked for a fresh PO instead of the last draft.
            if (StartNew)
            {
                StartNew = false;
                ResetForm(keepVendor: false);
                return;
            }

            // A blank PO field on a new draft still needs the next number.
            if (!_editing && string.IsNullOrWhiteSpace(_po.Text))
                _po.Text = DataFiles.NextPurchasePo();
            // Always keep one empty product line to type into.
            if (_lines.Count == 0)
                AddLine();
        }

        /// <summary>Assemble header, product lines, and footer cards for this page.</summary>
        private void BuildUi()
        {
            UiStyle.ApplyChildPage(this);
            Padding = new Padding(28, 16, 28, 20);
            AutoScroll = false;

            var footer = BuildFooter();
            footer.Dock = DockStyle.Bottom;

            var header = BuildHeader();
            header.Dock = DockStyle.Top;

            var lines = BuildLinesCard();
            lines.Dock = DockStyle.Fill;

            Controls.Add(lines);
            Controls.Add(header);
            Controls.Add(footer);

            LoadLookups();
            ResetForm(keepVendor: false);
        }

        /// <summary>PO header: vendor, dates, freight, and per-lb costs shared by every line.</summary>
        private CardPanel BuildHeader()
        {
            _headerCard = new CardPanel { Height = 376, Padding = new Padding(16, 10, 16, 10) };
            var card = _headerCard;

            _modeLabel = new Label
            {
                Text = "New Purchase",
                Font = Theme.SectionTitle,
                ForeColor = Theme.Navy,
                AutoSize = true,
                Location = new Point(20, 8)
            };
            card.Controls.Add(_modeLabel);

            var import = new Button
            {
                Text = "Import Invoice PDF",
                Size = new Size(160, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            Theme.StyleNavyButton(import);
            import.Click += (_, _) => ImportPdf();
            card.Controls.Add(import);
            import.Location = new Point(420, 6);
            card.Resize += (_, _) =>
                import.Location = new Point(Math.Max(220, card.Width - 180), 6);

            _po = AddField(card, "PO #", 20, 36, 130);
            _vendor = AddField(card, "VENDOR CODE", 164, 36, 160);
            _vendorName = AddField(card, "VENDOR", 338, 36, 250);

            _agreement = AddDate(card, "AGREEMENT DATE", 20, 86, 140);
            _expectedShip = AddDate(card, "EXPECTED SHIP DATE", 174, 86, 150);
            _vendorDue = AddDate(card, "VENDOR DUE DATE", 338, 86, 140);
            _status = AddCombo(card, "STATUS", 492, 86, 130);
            _status.DropDownStyle = ComboBoxStyle.DropDownList;
            SelectStatus(_status, "Pending");

            _ship = AddDate(card, "SHIP DATE", 20, 136, 120);
            _arrival = AddDate(card, "ARRIVAL DATE", 154, 136, 120);
            _forwarder = AddField(card, "FORWARDER", 288, 136, 130);
            _logistics = AddField(card, "LOGISTICS", 432, 136, 130);

            _freightCo = AddField(card, "FREIGHT CO", 20, 186, 140);
            _freightTerms = AddCombo(card, "FREIGHT TERMS", 174, 186, 130);
            _freightTerms.DropDownStyle = ComboBoxStyle.DropDownList;
            SelectFreightTerms(_freightTerms, "");
            _freight = AddCostField(card, "FREIGHT / LB", 318, 186, 120, out _freightLbHost);

            _location = AddField(card, "WAREHOUSE", 20, 236, 170);
            _otherCharges = new OtherChargesEditor { Location = new Point(20, 286) };
            _otherCharges.Changed += (_, _) =>
            {
                FitHeader();
                RecalcLines();
            };
            card.Controls.Add(_otherCharges);
            _forwarderLb = AddCostField(card, "FORWARDER / LB", 204, 236, 130, out _forwarderLbHost);
            _overhead = AddCostField(card, "OVERHEAD / LB", 348, 236, 120, out _overheadHost);

            _vendorCodeSuggest = new LookupSuggest(_vendor, () => _vendorHits, codeFirst: true, ApplyVendorHit);
            _vendorNameSuggest = new LookupSuggest(_vendorName, () => _vendorHits, codeFirst: false, ApplyVendorHit);
            _forwarderSuggest = new LookupSuggest(_forwarder, () => _forwarderHits, codeFirst: false, hit => ApplyNameHit(_forwarder, hit));
            _logisticsSuggest = new LookupSuggest(_logistics, () => _logisticsHits, codeFirst: false, hit => ApplyNameHit(_logistics, hit));
            _freightSuggest = new LookupSuggest(_freightCo, () => _freightHits, codeFirst: false, hit => ApplyNameHit(_freightCo, hit));
            _warehouseSuggest = new LookupSuggest(_location, () => _warehouseHits, codeFirst: false, hit => ApplyNameHit(_location, hit));
            foreach (var box in new[] { _overhead, _freight, _forwarderLb })
            {
                MoneyFormat.BindInput(box);
                box.TextChanged += (_, _) => RecalcLines();
            }

            _forwarder.TextChanged += (_, _) => SyncCostFields();
            _freightCo.TextChanged += (_, _) => SyncCostFields();
            SyncCostFields();
            return card;
        }

        /// <summary>Scrollable product table with column headers and an add-line bar.</summary>
        private CardPanel BuildLinesCard()
        {
            var card = new CardPanel { Padding = new Padding(1) };

            var addBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 48,
                BackColor = Theme.Paper,
                Padding = new Padding(12, 8, 12, 8)
            };
            var add = new Button
            {
                Text = "+",
                Width = 36,
                Dock = DockStyle.Left
            };
            Theme.StyleGoldButton(add);
            add.Click += (_, _) => AddLine();
            var hint = new Label
            {
                Text = "Type a vendor code or name to fill the order. Type an item code on a line to fill that product. Add lines for more products on this PO.",
                Font = Theme.Small,
                ForeColor = Theme.Muted,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0)
            };
            addBar.Controls.Add(hint);
            addBar.Controls.Add(add);

            var labels = new Panel
            {
                Dock = DockStyle.Top,
                Height = 28,
                BackColor = Theme.Navy
            };
            labels.Resize += (_, _) => labels.Invalidate();
            labels.Paint += (_, e) =>
            {
                var slots = PurchaseLineLayout.Slots(labels.Width);
                DrawHeader(e.Graphics, "ITEM", slots.Item);
                DrawHeader(e.Graphics, "DESCRIPTION", slots.Description);
                DrawHeader(e.Graphics, "COO", slots.Coo);
                DrawHeader(e.Graphics, "EXPIRATION", slots.Expiration);
                DrawHeader(e.Graphics, "PACK", slots.Pack, right: true);
                DrawHeader(e.Graphics, "CS", slots.Cases, right: true);
                DrawHeader(e.Graphics, "VOLUME", slots.Volume, right: true);
                DrawHeader(e.Graphics, "PRICE / LB", slots.Price, right: true);
                DrawHeader(e.Graphics, "TOTAL / LB", slots.TotalPerLb, right: true);
                DrawHeader(e.Graphics, "TOTAL", slots.Total, right: true);
            };

            _lineHost = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Theme.Paper,
                Padding = new Padding(8, 8, 8, 8)
            };
            _lineHost.Resize += (_, _) => LayoutLines();

            card.Controls.Add(_lineHost);
            card.Controls.Add(labels);
            card.Controls.Add(addBar);
            return card;
        }

        /// <summary>Append a blank product line and give it focus.</summary>
        private void AddLine()
        {
            var row = new PurchaseLineRow();
            row.AttachLookups(() => _itemHits);
            row.SetSharedCosts(SharedOverhead(), SharedFreight(), SharedForwarder(), SharedOther());
            row.Changed += (_, _) => UpdateTotals();
            row.RemoveRequested += (_, _) => RemoveLine(row);
            _lines.Add(row);
            _lineHost.Controls.Add(row);
            LayoutLines();
            row.FocusItem();
            UpdateTotals();
        }

        /// <summary>Drop a product line, keeping at least one empty row so the PO can still be typed.</summary>
        private void RemoveLine(PurchaseLineRow row)
        {
            _lines.Remove(row);
            _lineHost.Controls.Remove(row);
            row.Dispose();
            // A PO with zero lines cannot be saved; leave a blank row instead.
            if (_lines.Count == 0)
                AddLine();
            LayoutLines();
            UpdateTotals();
        }

        /// <summary>Stack product rows in the host and size the scrollbar to the last line.</summary>
        private void LayoutLines()
        {
            int y = _lineHost.Padding.Top;
            int width = Math.Max(640, _lineHost.ClientSize.Width - _lineHost.Padding.Horizontal - 8);
            foreach (var row in _lines)
            {
                row.SetBounds(_lineHost.Padding.Left, y, width, PurchaseLineRow.RowHeight);
                y += PurchaseLineRow.RowHeight + 6;
            }

            _lineHost.AutoScrollMinSize = new Size(0, y + 8);
        }

        /// <summary>Totals plus Save, Add Another, and Clear.</summary>
        private CardPanel BuildFooter()
        {
            var card = new CardPanel { Height = 78, Padding = new Padding(16, 10, 16, 10) };

            _save = new Button
            {
                Text = "Save Purchase",
                Size = new Size(150, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            Theme.StyleGoldButton(_save);
            _save.Click += (_, _) => SavePurchase();

            _another = new Button
            {
                Text = "Save and Next",
                Size = new Size(140, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            Theme.StyleNavyButton(_another);
            _another.Click += (_, _) => SavePurchase(keepVendor: true);

            var clear = new Button
            {
                Text = "Clear",
                Size = new Size(90, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            Theme.StyleOutlineButton(clear);
            clear.Click += (_, _) => ResetForm(keepVendor: false);

            _totalVolume = TotalLabel(card, "TOTAL VOLUME", 20, 16);
            _totalCost = TotalLabel(card, "TOTAL COST", 160, 16);
            _totalCost.Font = Theme.SectionTitle;
            _totalCost.ForeColor = Theme.Navy;

            card.Controls.Add(_save);
            card.Controls.Add(_another);
            card.Controls.Add(clear);
            card.Resize += (_, _) =>
            {
                _save.Location = new Point(Math.Max(360, card.Width - 174), 22);
                _another.Location = new Point(Math.Max(220, card.Width - 314), 22);
                clear.Location = new Point(Math.Max(120, card.Width - 414), 22);
            };

            return card;
        }

        /// <summary>Reload vendor, forwarder, logistics, freight, warehouse, and item lookups from live tables.</summary>
        private void LoadLookups()
        {
            _vendorHits.Clear();
            _forwarderHits.Clear();
            _logisticsHits.Clear();
            _freightHits.Clear();
            _warehouseHits.Clear();
            foreach (var record in DataFiles.VisibleRecords(DataFiles.Vendors))
            {
                string code = DataFiles.GetRecord(record, "Code").Trim();
                string name = DataFiles.PartyDocumentName(record);
                // Skip vendors that have neither a code nor a name to type.
                if (code.Length == 0 && name.Length == 0)
                    continue;
                var hit = new LookupSuggest.Hit(
                    code,
                    name,
                    DataFiles.GetRecord(record, "Terms"),
                    DataFiles.PartyCompanyName(record) + " " + DataFiles.PartyDba(record));
                _vendorHits.Add(hit);
                // Forwarder slot is a subset of vendors, not a separate table.
                if (VendorTypes.MatchesSlot(record, VendorTypes.SlotPurchaseForwarder))
                    _forwarderHits.Add(hit);
                // Logistics slot is also a vendor subset, not a separate table.
                if (VendorTypes.MatchesSlot(record, VendorTypes.SlotPurchaseLogistics))
                    _logisticsHits.Add(hit);
                if (VendorTypes.MatchesSlot(record, VendorTypes.SlotPurchaseFreight))
                    _freightHits.Add(hit);
                if (VendorTypes.MatchesSlot(record, VendorTypes.SlotPurchaseWarehouse))
                    _warehouseHits.Add(hit);
            }

            _itemHits.Clear();
            foreach (var record in DataFiles.VisibleRecords(DataFiles.ItemCodes))
            {
                string code = DataFiles.GetRecord(record, "Code").Trim();
                string description = DataFiles.GetRecord(record, "Description").Trim();
                string species = DataFiles.GetRecord(record, "Species").Trim();
                // Description is optional in item codes; species is the fallback label.
                if (description.Length == 0)
                    description = species;
                // An item with no code and no name cannot be looked up.
                if (code.Length == 0 && description.Length == 0)
                    continue;
                _itemHits.Add(new LookupSuggest.Hit(
                    code,
                    description,
                    DataFiles.GetRecord(record, "COO"),
                    species));
            }

            foreach (var row in _lines)
                row.AttachLookups(() => _itemHits);
        }

        /// <summary>Fill vendor code, name, and terms from a lookup pick.</summary>
        private void ApplyVendorHit(LookupSuggest.Hit hit)
        {
            _vendor.Text = hit.Code;
            _vendorName.Text = hit.Name;
        }

        /// <summary>Write a lookup name (or code if the name is blank) into a free-text field.</summary>
        private static void ApplyNameHit(TextBox box, LookupSuggest.Hit hit)
        {
            box.Text = hit.Name.Length > 0 ? hit.Name : hit.Code;
        }

        /// <summary>Push header per-lb costs onto every line and refresh PO totals.</summary>
        private void RecalcLines()
        {
            decimal overhead = SharedOverhead();
            decimal freight = SharedFreight();
            decimal forwarder = SharedForwarder();
            decimal other = SharedOther();
            foreach (var row in _lines)
                row.SetSharedCosts(overhead, freight, forwarder, other);
            UpdateTotals();
        }

        /// <summary>Sum line volume and cost for the footer.</summary>
        private void UpdateTotals()
        {
            decimal volume = 0;
            decimal cost = 0;
            foreach (var row in _lines)
            {
                var line = row.GetLine();
                volume += PurchaseLineRow.ParseNumber(line.Volume);
                cost += PurchaseLineRow.ParseNumber(line.TotalCost);
            }

            cost += _otherCharges?.FlatTotal() ?? 0;
            _totalVolume.Text = volume.ToString("0.###", CultureInfo.InvariantCulture);
            _totalCost.Text = MoneyFormat.Display(cost);
        }

        /// <summary>Pick an invoice PDF on this page; outgoing files open Create Invoice instead.</summary>
        private void ImportPdf()
        {
            var draft = PurchaseInvoiceImport.TryLoadPicked(this);
            if (draft == null)
                return;

            bool? incoming = PurchaseInvoiceImport.AskIncoming(this, draft);
            if (incoming == null)
                return;
            if (!PurchaseInvoiceImport.ConfirmBlank(this, draft, incoming.Value))
                return;

            // Invoices we issued belong on Create Invoice.
            if (!incoming.Value)
            {
                InvoicePdf.QueueImport(draft);
                return;
            }

            ApplyImport(draft);
        }

        /// <summary>Fill New Purchase from a vendor invoice we received.</summary>
        private void ApplyImport(PurchaseInvoiceDraft draft)
        {
            // Issued invoices belong on Create Invoice.
            if (draft.Incoming == false)
            {
                InvoicePdf.QueueImport(draft);
                return;
            }

            ResetForm(keepVendor: false);
            _importPdf = draft.Pdf;
            _importName = draft.FileName;

            string po = draft.Po.Trim();
            if (po.Length > 0)
                _po.Text = po;

            FillImportedVendor(draft.VendorCode, draft.VendorName);
            SetDate(_agreement, draft.InvoiceDate);
            SetDate(_ship, draft.ShipDate ?? draft.InvoiceDate);
            SetDate(_vendorDue, draft.DueDate);

            var existing = po.Length > 0
                ? DataFiles.FindPurchasesByPo(po)
                : new List<Dictionary<string, string>>();
            if (existing.Count > 0)
                ApplyExistingPurchaseExtras(existing);

            ClearLines();
            foreach (var line in draft.Lines)
            {
                AddLine();
                _lines[^1].FillFromLine(line);
            }

            if (_lines.Count == 0)
                AddLine();
            RecalcLines();

            if (!draft.HasText)
            {
                ToastAlert.Success(this, "No text could be read. Fill the purchase, then Save Purchase to keep the PDF.");
                return;
            }

            PurchaseInvoiceImport.WarnIfTotalsMismatch(this, draft);
            ToastAlert.Success(
                this,
                _editing
                    ? "Existing purchase loaded for edit from the vendor invoice. Review, then Save Changes."
                    : "Vendor invoice loaded as a purchase order. Review, then Save Purchase.");
        }

        /// <summary>Match a parsed vendor to the catalog, or type the parsed code and name.</summary>
        private void FillImportedVendor(string code, string name)
        {
            foreach (var hit in _vendorHits)
            {
                if (code.Length > 0 &&
                    hit.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                {
                    ApplyVendorHit(hit);
                    return;
                }
            }

            foreach (var hit in _vendorHits)
            {
                if (name.Length > 0 &&
                    hit.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    ApplyVendorHit(hit);
                    return;
                }
            }

            if (code.Length > 0)
                _vendor.Text = code;
            if (name.Length > 0)
                _vendorName.Text = name;
        }

        /// <summary>Keep warehouse, freight, and status from the stored PO when the PDF did not name them.</summary>
        private void ApplyExistingPurchaseExtras(List<Dictionary<string, string>> existing)
        {
            var first = existing[0];
            string po = DataFiles.GetRecord(first, "PO #");
            if (string.IsNullOrWhiteSpace(_location.Text))
                _location.Text = DataFiles.GetRecord(first, "Location");
            if (string.IsNullOrWhiteSpace(_forwarder.Text))
                _forwarder.Text = DataFiles.GetRecord(first, "Forwarder");
            if (string.IsNullOrWhiteSpace(_logistics.Text))
                _logistics.Text = DataFiles.GetRecord(first, "Logistics");
            if (string.IsNullOrWhiteSpace(_freightCo.Text))
                _freightCo.Text = DataFiles.GetRecordAny(first, DataFiles.FreightCompanyColumn);
            if (string.IsNullOrWhiteSpace(_freightTerms.Text))
                SelectFreightTerms(_freightTerms, DataFiles.GetRecord(first, DataFiles.FreightTermsColumn));
            if (string.IsNullOrWhiteSpace(_overhead.Text))
                _overhead.Text = MoneyFormat.Display(DataFiles.GetRecord(first, "Overhead / LB"));
            if (string.IsNullOrWhiteSpace(_freight.Text))
                _freight.Text = MoneyFormat.Display(DataFiles.GetRecord(first, "Freight / LB"));
            if (string.IsNullOrWhiteSpace(_forwarderLb.Text))
                _forwarderLb.Text = MoneyFormat.Display(DataFiles.GetRecord(first, "Forwarder / LB"));
            if (_otherCharges.Collect().Count == 0)
                _otherCharges.Set(DataFiles.OtherCharges(first));
            if (!_expectedShip.Checked)
                SetDate(_expectedShip, DataFiles.GetRecord(first, "Expected Ship Date"));
            if (!_vendorDue.Checked)
                SetDate(_vendorDue, DataFiles.GetRecord(first, "Vendor Due Date"));
            if (!_ship.Checked)
                SetDate(_ship, DataFiles.GetRecord(first, "Ship Date"));
            if (!_arrival.Checked)
                SetDate(_arrival, DataFiles.GetRecord(first, "Arrival Date"));
            SelectStatus(_status, DataFiles.GetRecord(first, "Status"));
            SyncCostFields();

            _editPo = po;
            _loadedItems.Clear();
            foreach (var row in existing)
            {
                string item = DataFiles.GetRecord(row, "Item Code").Trim();
                if (item.Length > 0)
                    _loadedItems.Add(item);
            }

            SetMode(true);
        }

        /// <summary>Insert or update one purchases row per product line, then refresh the PO PDF.</summary>
        private void SavePurchase(bool keepVendor = false)
        {
            if (!AppLock.HasFolder())
            {
                ToastAlert.Error(this, AppLock.NeedStoreMessage());
                return;
            }

            DataFiles.EnsurePurchaseColumns();
            string po = _po.Text.Trim();
            // PO # is the document key for every line on this order.
            if (po.Length == 0)
            {
                ToastAlert.Error(this, "Enter a PO #.");
                return;
            }

            var lines = _lines.Select(row => row.GetLine())
                .Where(line => line.ItemCode.Length > 0 || line.Description.Length > 0)
                .ToList();
            // Blank rows are only placeholders for typing.
            if (lines.Count == 0)
            {
                ToastAlert.Error(this, "Add at least one product line.");
                return;
            }

            // A purchase without a vendor cannot be posted.
            if (string.IsNullOrWhiteSpace(_vendor.Text) &&
                string.IsNullOrWhiteSpace(_vendorName.Text))
            {
                ToastAlert.Error(this, "Pick a vendor.");
                return;
            }

            RecalcLines();
            var savedItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            MutateResult? last = null;
            try
            {
                foreach (var line in lines)
                {
                    var values = BuildValues(po, line);
                    string item = line.ItemCode;
                    // Same PO + item already exists: update that row instead of inserting a duplicate.
                    bool exists = _editing &&
                                  _loadedItems.Contains(item) &&
                                  po.Equals(_editPo, StringComparison.OrdinalIgnoreCase);
                    last = exists
                        ? DataFiles.MutateUpdate(
                            DataFiles.PurchaseSales,
                            record =>
                                DataFiles.NormalizePo(DataFiles.GetRecord(record, "PO #")) ==
                                DataFiles.NormalizePo(_editPo) &&
                                DataFiles.GetRecord(record, "Item Code").Trim()
                                    .Equals(item, StringComparison.OrdinalIgnoreCase),
                            values)
                        : DataFiles.MutateInsert(DataFiles.PurchaseSales, values);
                    // Stop so remaining lines are not written after a failed mutate.
                    if (last is not { Ok: true })
                    {
                        ToastAlert.Error(this, last?.Message ?? "Could not save that line.");
                        return;
                    }

                    // Track saved items so removed lines can be deleted after the loop.
                    if (item.Length > 0)
                        savedItems.Add(item);
                }

                // Lines dropped in the editor must be deleted from the original PO.
                if (_editing)
                {
                    foreach (string oldItem in _loadedItems)
                    {
                        // Still on this PO, so keep the row.
                        if (savedItems.Contains(oldItem) &&
                            po.Equals(_editPo, StringComparison.OrdinalIgnoreCase))
                            continue;
                        var doomed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["PO #"] = _editPo,
                            ["Item Code"] = oldItem
                        };
                        last = DataFiles.MutateDelete(DataFiles.PurchaseSales, doomed);
                        // Stop so remaining dropped lines are not deleted after a failed mutate.
                        if (last is not { Ok: true })
                        {
                            ToastAlert.Error(this, last?.Message ?? "Could not remove that line.");
                            return;
                        }
                    }
                }
            }
            // Mutate can throw when the store is locked or the row is missing.
            catch (Exception ex)
            {
                ToastAlert.Error(this, ex.Message);
                return;
            }

            try
            {
                if (_editing)
                    DataFiles.RetireStoredPdf(DataFiles.PdfKindPurchase, _editPo, po);
                string? pdfPath = PurchaseDocument.SaveFromPo(po);
                if (!string.IsNullOrWhiteSpace(pdfPath))
                    DataFiles.OpenPdf(pdfPath, DataFiles.PdfKindPurchase, po);
            }
            catch (Exception ex)
            {
                ToastAlert.Error(this, ex.Message);
            }

            if (_importPdf is { Length: > 0 })
            {
                try
                {
                    PurchaseInvoiceImport.AttachToPo(po, _importName, _importPdf);
                }
                catch (Exception ex)
                {
                    ToastAlert.Error(this, ex.Message);
                }
            }

            ToastAlert.Success(this, last is { Queued: true }
                ? last.Value.Message
                : _editing ? "The purchase was updated." : "The purchase was saved.");

            // Add Another starts a new PO with the same vendor on this page.
            if (keepVendor)
            {
                ResetForm(keepVendor: true);
                return;
            }

            ResetForm(keepVendor: false);
            Navigator.GoToAndSearch(AppPage.PurchaseSales, po);
        }

        /// <summary>Map header fields plus one product line onto a purchases-table row.</summary>
        private Dictionary<string, string> BuildValues(string po, PurchaseLine line)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["PO #"] = po,
                ["Vendor Code"] = _vendor.Text.Trim(),
                ["Vendor"] = _vendorName.Text.Trim(),
                ["Location"] = _location.Text.Trim(),
                ["Item Code"] = line.ItemCode,
                ["Description"] = line.Description,
                ["COO"] = line.Coo,
                ["Pack Size"] = line.PackSize,
                ["CS"] = line.Cases,
                ["Volume"] = line.Volume,
                ["Price Paid / LB"] = MoneyFormat.Store(line.Price),
                ["Overhead / LB"] = MoneyFormat.Store(_overhead.Text),
                ["Freight / LB"] = MoneyFormat.Store(_freight.Text),
                [DataFiles.FreightCompanyColumn] = _freightCo.Text.Trim(),
                [DataFiles.FreightTermsColumn] = _freightTerms.Text.Trim(),
                ["Forwarder / LB"] = MoneyFormat.Store(_forwarderLb.Text),
                ["Other / LB"] = MoneyFormat.Store(_otherCharges.PerPoundTotal()),
                [DataFiles.OtherChargesColumn] = DataFiles.FormatOtherCharges(_otherCharges.Collect()),
                ["Total Cost / LB"] = MoneyFormat.Store(line.TotalPerLb),
                ["Total Cost"] = MoneyFormat.Store(line.TotalCost),
                ["Agreement Date"] = DateText(_agreement),
                ["Expected Ship Date"] = DateText(_expectedShip),

                ["Vendor Due Date"] = DateText(_vendorDue),
                ["Ship Date"] = DateText(_ship),
                ["Arrival Date"] = DateText(_arrival),
                ["Forwarder"] = _forwarder.Text.Trim(),
                ["Logistics"] = _logistics.Text.Trim(),
                ["Status"] = _status.Text.Trim(),
                [DataFiles.SaleByDateColumn] = line.ExpirationDate
            };
        }

        /// <summary>Load every product on this PO into the form for edit.</summary>
        private void LoadOrder(Dictionary<string, string> record)
        {
            string po = DataFiles.GetRecord(record, "PO #");
            var rows = DataFiles.FindPurchasesByPo(po);
            // The clicked row is enough to edit even if the PO lookup returned nothing.
            if (rows.Count == 0)
                rows.Add(record);

            ClearLines();
            _editPo = po;
            _loadedItems.Clear();
            _po.Text = po;
            _vendor.Text = DataFiles.GetRecord(rows[0], "Vendor Code");
            _vendorName.Text = DataFiles.GetRecord(rows[0], "Vendor");
            _location.Text = DataFiles.GetRecord(rows[0], "Location");

            SetDate(_agreement, DataFiles.GetRecord(rows[0], "Agreement Date"));
            SetDate(_expectedShip, DataFiles.GetRecord(rows[0], "Expected Ship Date"));
            SetDate(_vendorDue, DataFiles.GetRecord(rows[0], "Vendor Due Date"));
            SetDate(_ship, DataFiles.GetRecord(rows[0], "Ship Date"));
            SetDate(_arrival, DataFiles.GetRecord(rows[0], "Arrival Date"));
            _forwarder.Text = DataFiles.GetRecord(rows[0], "Forwarder");
            _logistics.Text = DataFiles.GetRecord(rows[0], "Logistics");
            _freightCo.Text = DataFiles.GetRecordAny(rows[0], DataFiles.FreightCompanyColumn);
            SelectFreightTerms(_freightTerms, DataFiles.GetRecord(rows[0], DataFiles.FreightTermsColumn));
            SelectStatus(_status, DataFiles.GetRecord(rows[0], "Status"));
            _overhead.Text = MoneyFormat.Display(DataFiles.GetRecord(rows[0], "Overhead / LB"));
            _freight.Text = MoneyFormat.Display(DataFiles.GetRecord(rows[0], "Freight / LB"));
            _forwarderLb.Text = MoneyFormat.Display(DataFiles.GetRecord(rows[0], "Forwarder / LB"));
            _otherCharges.Set(DataFiles.OtherCharges(rows[0]));
            SyncCostFields();

            foreach (var row in rows)
            {
                AddLine();
                var line = _lines[^1];
                line.FillFromRecord(row);
                string item = DataFiles.GetRecord(row, "Item Code").Trim();
                // Remember loaded items so a later save can delete ones the user removed.
                if (item.Length > 0)
                    _loadedItems.Add(item);
            }

            RecalcLines();
            SetMode(true);
        }

        /// <summary>Clear the draft, optionally keeping the vendor for Add Another.</summary>
        private void ResetForm(bool keepVendor)
        {
            string vendorCode = keepVendor ? _vendor.Text.Trim() : "";
            string vendorName = keepVendor ? _vendorName.Text.Trim() : "";
            string location = keepVendor ? _location.Text : "";
            string freightCo = keepVendor ? _freightCo.Text.Trim() : "";
            string freightTerms = keepVendor ? _freightTerms.Text.Trim() : "";

            _importPdf = null;
            _importName = "";
            ClearLines();
            _loadedItems.Clear();
            _po.Text = DataFiles.NextPurchasePo();
            _overhead.Text = "";
            _freight.Text = "";
            _forwarderLb.Text = "";
            _otherCharges.Set(Array.Empty<DataFiles.OtherCharge>());
            _agreement.Value = DateTime.Today;
            _agreement.Checked = true;
            Uncheck(_expectedShip);
            Uncheck(_vendorDue);
            Uncheck(_ship);
            Uncheck(_arrival);
            _forwarder.Text = "";
            _logistics.Text = "";
            SelectStatus(_status, "Pending");
            _freightCo.Text = freightCo;
            SelectFreightTerms(_freightTerms, freightTerms);

            // Add Another reuses vendor/location; a full clear does not.
            if (keepVendor)
            {
                _vendor.Text = vendorCode;
                _vendorName.Text = vendorName;
                _location.Text = location;
            }
            // Full Clear wipes vendor/location so the next PO starts blank.
            else
            {
                _vendor.Text = "";
                _vendorName.Text = "";
                _location.Text = "";
            }

            SetMode(false);
            AddLine();
            SyncCostFields();
            _po.Focus();
            UpdateTotals();
        }

        /// <summary>Dispose every product row before loading or resetting the PO.</summary>
        private void ClearLines()
        {
            foreach (var row in _lines.ToList())
            {
                _lineHost.Controls.Remove(row);
                row.Dispose();
            }

            _lines.Clear();
        }

        /// <summary>Switch captions and hide Add Another while editing an existing PO.</summary>
        private void SetMode(bool editing)
        {
            _editing = editing;
            _modeLabel.Text = editing ? "Edit Purchase" : "New Purchase";
            _save.Text = editing ? "Save Changes" : "Save Purchase";
            _another.Visible = !editing;
        }

        /// <summary>
        /// Freight / LB sits after Freight Terms when Freight Co is filled.
        /// Warehouse stays on the last named row; Other sits under Warehouse.
        /// Forwarder / LB and Overhead / LB follow Warehouse when they show.
        /// </summary>
        private void SyncCostFields()
        {
            bool showFreight = _freightCo.Text.Trim().Length > 0;
            bool showForwarder = _forwarder.Text.Trim().Length > 0;
            bool showOverhead = HasCost(_overhead.Text);

            if (!showFreight)
                _freight.Text = "";
            if (!showForwarder)
                _forwarderLb.Text = "";

            _freightLbHost.Visible = showFreight;
            _forwarderLbHost.Visible = showForwarder;
            _overheadHost.Visible = showOverhead;

            const int freightY = 186;
            const int lastY = 236;
            _freightLbHost.Location = new Point(_freightTerms.Right + 14, freightY);

            int x = (_location.Parent?.Right ?? 190) + 14;
            if (showForwarder)
            {
                _forwarderLbHost.Location = new Point(x, lastY);
                x += _forwarderLbHost.Width + 14;
            }

            if (showOverhead)
                _overheadHost.Location = new Point(x, lastY);

            if (_otherCharges != null)
            {
                int otherY = (_location.Parent?.Bottom ?? 278) + 8;
                _otherCharges.Location = new Point(20, otherY);
            }

            FitHeader();
            RecalcLines();
        }

        /// <summary>Grow the header when Other extras add rows.</summary>
        private void FitHeader()
        {
            if (_headerCard == null || _otherCharges == null)
                return;
            int bottom = 278;
            bottom = Math.Max(bottom, _otherCharges.Bottom);
            if (_forwarderLbHost.Visible)
                bottom = Math.Max(bottom, _forwarderLbHost.Bottom);
            if (_overheadHost.Visible)
                bottom = Math.Max(bottom, _overheadHost.Bottom);
            int height = Math.Max(376, bottom + 16);
            if (_headerCard.Height != height)
                _headerCard.Height = height;
        }

        private static bool HasCost(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;
            return MoneyFormat.TryParse(text, out decimal amount) ? amount != 0 : text.Trim().Length > 0;
        }

        /// <summary>Header overhead / lb applied to every product line.</summary>
        private decimal SharedOverhead() =>
            _overheadHost.Visible ? PurchaseLineRow.ParseNumber(_overhead.Text) : 0;
        /// <summary>Header freight / lb applied to every product line.</summary>
        private decimal SharedFreight() =>
            _freightLbHost.Visible ? PurchaseLineRow.ParseNumber(_freight.Text) : 0;
        /// <summary>Header forwarder / lb applied to every product line.</summary>
        private decimal SharedForwarder() =>
            _forwarderLbHost.Visible ? PurchaseLineRow.ParseNumber(_forwarderLb.Text) : 0;
        /// <summary>Header other / lb (sum of per-pound extras) applied to every product line.</summary>
        private decimal SharedOther() => _otherCharges?.PerPoundTotal() ?? 0;

        /// <summary>Paint a navy column caption into a line-header slot.</summary>
        private static void DrawHeader(Graphics g, string text, Rectangle slot, bool right = false)
        {
            var align = right ? TextFormatFlags.Right : TextFormatFlags.Left;
            TextRenderer.DrawText(
                g,
                text,
                Theme.Caption,
                new Rectangle(slot.X, 0, slot.Width, 28),
                Theme.HeaderText,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        /// <summary>Caption plus value label used for footer totals.</summary>
        private static Label TotalLabel(Control parent, string caption, int x, int y)
        {
            var label = new Label { Text = caption };
            Theme.StyleFieldLabel(label);
            label.Location = new Point(x, y);
            var value = new Label
            {
                Location = new Point(x, y + 16),
                AutoSize = true,
                Font = Theme.Body,
                ForeColor = Theme.Ink,
                TextAlign = ContentAlignment.MiddleLeft
            };
            parent.Controls.Add(label);
            parent.Controls.Add(value);
            return value;
        }

        /// <summary>Labeled text box placed at a fixed header coordinate.</summary>
        private static TextBox AddField(Control parent, string caption, int x, int y, int width) =>
            AddCostField(parent, caption, x, y, width, out _);

        /// <summary>Labeled cost box in a host panel so / lb fields can show or hide together.</summary>
        private static TextBox AddCostField(
            Control parent,
            string caption,
            int x,
            int y,
            int width,
            out Panel host)
        {
            host = new Panel
            {
                Location = new Point(x, y),
                Size = new Size(width, 42)
            };
            var label = new Label { Text = caption, Location = new Point(0, 0) };
            Theme.StyleFieldLabel(label);
            var box = new TextBox
            {
                Location = new Point(0, 16),
                Size = new Size(width, 26)
            };
            Theme.StyleField(box);
            host.Controls.Add(label);
            host.Controls.Add(box);
            parent.Controls.Add(host);
            return box;
        }

        /// <summary>Labeled combo placed at a fixed header coordinate.</summary>
        private static ComboBox AddCombo(Control parent, string caption, int x, int y, int width)
        {
            var label = new Label { Text = caption };
            Theme.StyleFieldLabel(label);
            label.Location = new Point(x, y);
            var box = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown,
                Location = new Point(x, y + 16),
                Size = new Size(width, 26)
            };
            Theme.StyleCombo(box);
            parent.Controls.Add(label);
            parent.Controls.Add(box);
            return box;
        }

        /// <summary>Optional date picker; unchecked dates are stored blank.</summary>
        private static DateTimePicker AddDate(Control parent, string caption, int x, int y, int width)
        {
            var label = new Label { Text = caption };
            Theme.StyleFieldLabel(label);
            label.Location = new Point(x, y);
            var box = new DateTimePicker
            {
                Format = DateTimePickerFormat.Short,
                ShowCheckBox = true,
                Checked = false,
                Location = new Point(x, y + 16),
                Size = new Size(width, 26),
                Font = Theme.Body
            };
            parent.Controls.Add(label);
            parent.Controls.Add(box);
            return box;
        }

        /// <summary>Store a checked date, or blank when the picker is unchecked.</summary>
        private static string DateText(DateTimePicker picker) =>
            picker.Checked ? CsvIO.Date(picker.Value.Date) : "";

        /// <summary>Check the picker when the cell parses; leave it unchecked for blank/invalid text.</summary>
        private static void SetDate(DateTimePicker picker, string text)
        {
            // Accept both the app date format and a general parse.
            if (NumericDateBox.TryParseCell(text, out var date) ||
                DateTime.TryParse(text, out date))
            {
                picker.Value = date.Date;
                picker.Checked = true;
            }
            // Blank or junk should not invent a date.
            else
            {
                picker.Checked = false;
            }
        }

        /// <summary>Check the picker when a parsed PDF date is present.</summary>
        private static void SetDate(DateTimePicker picker, DateTime? date)
        {
            if (date == null)
                return;
            picker.Value = date.Value.Date;
            picker.Checked = true;
        }

        /// <summary>Clear an optional date so it is not saved.</summary>
        private static void Uncheck(DateTimePicker picker) => picker.Checked = false;

        /// <summary>Select Collect or Delivered, adding unknown stored values so older rows still display.</summary>
        private static void SelectFreightTerms(ComboBox box, string? value)
        {
            if (box.Items.Count == 0)
                box.Items.AddRange(new object[] { "Collect", "Delivered" });

            string pick = (value ?? "").Trim();
            if (pick.Length == 0)
            {
                box.SelectedIndex = -1;
                return;
            }

            foreach (object item in box.Items)
            {
                if (string.Equals(item.ToString(), pick, StringComparison.OrdinalIgnoreCase))
                {
                    box.SelectedItem = item;
                    return;
                }
            }

            box.Items.Add(pick);
            box.SelectedItem = pick;
        }

        /// <summary>Map older status words onto the purchase combo values.</summary>
        private static void SelectStatus(ComboBox box, string? value)
        {
            // Fill the list once; the designer does not own these items.
            if (box.Items.Count == 0)
                box.Items.AddRange(new object[] { "Pending", "Sent", "Confirmed", "Complete" });

            string pick = (value ?? "").Trim();
            // Older rows used Open/Paid; the combo only has Pending/Complete.
            if (pick.Equals("Open", StringComparison.OrdinalIgnoreCase))
                pick = "Pending";
            // Paid purchases are treated as Complete in the current status list.
            if (pick.Equals("Paid", StringComparison.OrdinalIgnoreCase))
                pick = "Complete";
            box.SelectedItem = pick.Length > 0 ? pick : "Pending";
            // Unknown text would leave the combo empty.
            if (box.SelectedIndex < 0)
                box.SelectedItem = "Pending";
        }

    }
}
