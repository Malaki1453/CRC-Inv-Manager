using System.Globalization;

namespace CastRightCatchInvManagement
{
    /// <summary>
    /// Read-only popup of a grid row. Purchases and sales show the whole order plus an item table.
    /// Customers and vendors open the identity and history view.
    /// Inventory shows item fields and a lots table (purchase PO in, sales out, remaining lb).
    /// </summary>
    internal sealed class RecordDetailsForm : Form
    {
        private DataGridView? _lotsGrid;
        private WaitSpinner? _lotsSpinner;
        private CancellationTokenSource? _lotsLoad;
        private DataGridView? _statementsGrid;
        private CancellationTokenSource? _statementsLoad;
        private Panel? _invoiceSplit;
        private CardPanel? _invoiceFieldsCard;
        private Button? _receivePayment;
        private Button? _invoiceSale;
        private Button? _readyToInvoice;
        private Button? _editSource;
        private Label? _saleStatusValue;
        private string _itemCode = "";
        private string _itemDescription = "";
        private bool _itemFrozen;
        private readonly Dictionary<string, string> _sourceRecord;
        private readonly string _heading;
        private readonly string? _table;
        /// <summary>
        /// Lot totals by normalized PO. Each snap is purchased/sold/vendor plus SO # : lbs.
        /// The dictionary key is the normalized PO # (or "(no lot)" when PO is blank).
        /// </summary>
        private readonly Dictionary<string, LotSnap> _lots = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// Grid row index for each lot key (normalized PO) so we update in place instead of appending duplicates.
        /// </summary>
        private readonly Dictionary<string, int> _lotRows = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Lot keys (normalized PO) whose sales list is currently expanded under the purchase row.</summary>
        private readonly HashSet<string> _expandedLots = new(StringComparer.OrdinalIgnoreCase);
        private int _lotsPaintedAt;
        private bool _lotsDone;
        private LotFilter _lotFilter = LotFilter.All;
        private Button? _filterAll;
        private Button? _filterInStock;
        private Button? _filterSoldOut;
        /// <summary>Open the matching details view: customer/vendor history, item lots, or a field popup.</summary>
        public static void ShowRecord(
            IWin32Window? owner,
            string title,
            Dictionary<string, string> record,
            string? table = null,
            bool includeHidden = false)
        {
            // Customers have identity plus invoice/sale history, not a field list.
            if (IsCustomer(title, table))
            {
                CustomerHistoryForm.ShowFor(owner, record);
                return;
            }

            // Vendors use the same history view, filtered to purchases.
            if (IsVendor(title, table))
            {
                CustomerHistoryForm.ShowVendor(owner, record);
                return;
            }

            var form = new RecordDetailsForm(title, record, table, includeHidden);
            // Lots scan in the background, so inventory stays modeless.
            if (IsItem(title, table))
            {
                form.FormClosed += (_, _) => form.Dispose();
                form.Show();
                form.Activate();
                return;
            }

            using (form)
            {
                // owner is the parent window when one was passed; ShowDialog(owner) keeps this popup modal to it.
                if (owner != null)
                    form.ShowDialog(owner);
                // No owner (e.g. opened from a modeless host): show an unowned modal so the form still blocks until Close.
                else
                    form.ShowDialog();
            }
        }

        /// <summary>Build header, body, and footer for an order, inventory item, or generic field list.</summary>
        private RecordDetailsForm(string title, Dictionary<string, string> record, string? table, bool includeHidden = false)
        {
            string heading = string.IsNullOrWhiteSpace(title) ? "Details" : title;
            _heading = heading;
            _table = table;
            _sourceRecord = new Dictionary<string, string>(record);
            bool purchase = IsPurchase(title, table);
            bool sale = IsSale(title, table);
            bool item = IsItem(title, table);
            bool invoice = IsInvoice(title, table);
            if (item)
            {
                _itemCode = DataFiles.GetRecord(record, "Code").Trim();
                _itemDescription = DataFiles.GetRecordAny(record, "Description", "Species");
                _itemFrozen = DataFiles.ItemConditionIsFrozen(
                    DataFiles.GetRecord(record, DataFiles.ItemConditionColumn));
            }
            var lines = purchase
                ? DataFiles.FindPurchasesByPo(DataFiles.GetRecord(record, "PO #"), includeHidden)
                : sale
                    ? SaleLines(record, includeHidden)
                    : new List<Dictionary<string, string>>();
            // The clicked row is enough to show details even if the PO lookup returned nothing.
            if ((purchase || sale) && lines.Count == 0)
                lines.Add(record);

            var first = lines.Count > 0 ? lines[0] : record;
            string name = purchase
                ? First(first, "PO #", "Vendor", "Vendor Code")
                : sale
                    ? First(first, "PO #", "SO #", "Customer", "Customer Code")
                    : item
                        ? First(record, "Code", "Description", "Name")
                        : First(record, "Name", "Customer", "Vendor", "Invoice #", "PO #", "SO #");
            Text = name.Length > 0 ? heading + "  ·  " + name : heading + " details";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = true;
            MaximizeBox = true;
            ShowInTaskbar = item;
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = new SizeF(7F, 15F);
            ClientSize = purchase || sale || item || invoice ? new Size(980, 720) : new Size(640, 640);
            MinimumSize = new Size(480, 400);
            BackColor = Theme.Cream;
            Font = Theme.Body;
            ForeColor = Theme.Ink;
            // AppIcon is null when brand assets failed to load; skip so WinForms keeps the default icon.
            if (BrandAssets.AppIcon != null)
                Icon = BrandAssets.AppIcon;

            var header = Chrome(
                name.Length > 0 ? name : heading,
                purchase ? "Purchase order  ·  " + lines.Count + " item" + (lines.Count == 1 ? "" : "s")
                : sale ? "Sales order  ·  " + lines.Count + " item" + (lines.Count == 1 ? "" : "s")
                : item ? "Lots"
                : invoice ? "Invoice  ·  linked bank statements"
                : heading + " details");

            var footer = Footer();
            Control body = purchase || sale
                ? BuildOrderBody(purchase, first, lines, record)
                : item
                    ? BuildItemLotsTable(record)
                    : invoice
                        ? BuildInvoiceBody(record)
                        : BuildFieldBody(heading, record);

            Controls.Add(body);
            Controls.Add(footer);
            Controls.Add(header);

            // item is true for inventory / item-code rows; only those scan purchases and sales into lots.
            if (item)
            {
                // Start after the empty grid is on screen so the spinner can paint.
                Shown += (_, _) => StartLotsLoad();
            }

            // Invoice details load tagged bank lines after the window is on screen.
            if (invoice)
                Shown += (_, _) => StartStatementsLoad();
        }

        /// <summary>Sales-order lines by SO # when present, otherwise by customer PO.</summary>
        private static List<Dictionary<string, string>> SaleLines(Dictionary<string, string> record, bool includeHidden)
        {
            string so = DataFiles.GetRecord(record, "SO #").Trim();
            if (so.Length > 0)
                return DataFiles.FindSalesBySo(so, includeHidden);
            return DataFiles.FindSalesByPo(DataFiles.SalePo(record), includeHidden);
        }

        /// <summary>Cancel the lots scan so closing the window does not keep the background work running.</summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _lotsLoad?.Cancel();
            _statementsLoad?.Cancel();
            base.OnFormClosing(e);
        }

        /// <summary>Dispose the lots-scan cancellation source with this form.</summary>
        protected override void Dispose(bool disposing)
        {
            // disposing is true for managed cleanup; skip when the finalizer is running.
            if (disposing)
            {
                _lotsLoad?.Dispose();
                _statementsLoad?.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>Party card, order header card, and the items grid for a purchase or sale.</summary>
        private Control BuildOrderBody(
            bool purchase,
            Dictionary<string, string> header,
            List<Dictionary<string, string>> lines,
            Dictionary<string, string> clicked)
        {
            var split = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Cream,
                Padding = new Padding(20, 12, 20, 8)
            };

            var itemsCard = new CardPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(1)
            };
            itemsCard.Controls.Add(MakeItemsGrid(purchase, lines, clicked));
            itemsCard.Controls.Add(SectionBar("ITEMS"));

            const int columns = 3;
            var orderFields = HeaderFields(purchase, header);
            int orderRows = Math.Max(1, (orderFields.Count + columns - 1) / columns);
            var headCard = LabeledFieldsCard(
                "ORDER",
                orderFields,
                purchase ? "Purchase" : "Sale",
                columns,
                28 + 16 + orderRows * 40);

            var partyFields = PartyFields(purchase, header);
            int partyRows = Math.Max(1, (partyFields.Count + columns - 1) / columns);
            var partyCard = LabeledFieldsCard(
                purchase ? "VENDOR" : "CUSTOMER",
                partyFields,
                purchase ? "Vendor" : "Customer",
                columns,
                28 + 16 + partyRows * 40);

            split.Controls.Add(itemsCard);
            split.Controls.Add(headCard);
            split.Controls.Add(partyCard);
            return split;
        }

        /// <summary>
        /// Item header from the clicked inventory row, plus an empty lots grid that fills from a background scan.
        /// </summary>
        private Control BuildItemLotsTable(Dictionary<string, string> item)
        {
            var wrap = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Cream,
                Padding = new Padding(0)
            };
            _lotsGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToOrderColumns = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoGenerateColumns = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Margin = new Padding(0),
                BorderStyle = BorderStyle.None
            };
            Theme.StyleGrid(_lotsGrid);
            FadeLotsGrid(true);
            _lotsGrid.ColumnHeadersHeight = 32;
            _lotsGrid.RowTemplate.Height = 32;
            AddCol(_lotsGrid, "Lot (PO #)", 110);
            AddCol(_lotsGrid, "Vendor", 180, 160);
            AddCol(_lotsGrid, "Volume (lb)", 100);
            AddCol(_lotsGrid, "Sold (lb)", 90);
            AddCol(_lotsGrid, "Balance (lb)", 100);
            AddCol(_lotsGrid, "Price / lb", 90);
            var overrideCol = new DataGridViewCheckBoxColumn
            {
                Name = "OverrideMinProfit",
                HeaderText = "Override min. profit",
                Width = 72,
                FillWeight = 72,
                TrueValue = true,
                FalseValue = false,
                ReadOnly = false
            };
            _lotsGrid.Columns.Add(overrideCol);
            AddCol(_lotsGrid, "Purchased date", 110);
            AddCol(_lotsGrid, "Expiration date", 110);
            foreach (DataGridViewColumn col in _lotsGrid.Columns)
            {
                if (col.Name != "OverrideMinProfit")
                    col.ReadOnly = true;
            }

            _lotsGrid.CellContentClick += OnOverrideMinProfitClick;

            var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Cream };
            _lotsSpinner = new WaitSpinner
            {
                Size = new Size(48, 48),
                BackColor = Theme.Cream
            };
            host.Controls.Add(_lotsGrid);
            host.Controls.Add(_lotsSpinner);
            _lotsSpinner.BringToFront();
            _lotsGrid.CellMouseClick += OnLotRowClick;
            void CenterSpinner()
            {
                // Resize can fire after the spinner was disposed with the form.
                if (_lotsSpinner == null)
                    return;
                _lotsSpinner.Location = new Point(
                    Math.Max(0, (host.ClientSize.Width - _lotsSpinner.Width) / 2),
                    Math.Max(0, (host.ClientSize.Height - _lotsSpinner.Height) / 2));
            }

            host.Resize += (_, _) => CenterSpinner();
            CenterSpinner();

            var fields = new List<KeyValuePair<string, string>>();
            foreach (var key in new[]
                     {
                         "Code", "Description", "Species", "COO", "Pack Size", "Scientific Name",
                         DataFiles.ItemConditionColumn
                     })
            {
                string value = DataFiles.GetRecord(item, key).Trim();
                if (key.Equals(DataFiles.ItemConditionColumn, StringComparison.OrdinalIgnoreCase))
                    value = DataFiles.NormalizeItemCondition(value);
                // Skip empty item fields so the header card only shows what is filled.
                if (value.Length == 0)
                    continue;
                string label = key.Equals(DataFiles.ItemConditionColumn, StringComparison.OrdinalIgnoreCase)
                    ? "Product Condition"
                    : key;
                fields.Add(new KeyValuePair<string, string>(label, value));
            }

            decimal minProfit = DataFiles.ItemMinimumProfit(DataFiles.GetRecord(item, "Code"));
            fields.Add(new KeyValuePair<string, string>(
                DataFiles.MinimumProfitColumn,
                MoneyFormat.Display(minProfit)));

            wrap.Controls.Add(host);
            wrap.Controls.Add(BuildLotFilterBar());
            // Skip the item card when every header field is blank.
            if (fields.Count > 0)
            {
                int rows = Math.Max(1, (fields.Count + 2) / 3);
                var itemCard = LabeledFieldsCard("ITEM", fields, "Item", 3, 28 + 16 + rows * 40);
                itemCard.Margin = new Padding(0);
                wrap.Controls.Add(itemCard);
            }

            return wrap;
        }

        /// <summary>All / in stock / sold out. Does not re-query; it only hides rows already loaded.</summary>
        private Control BuildLotFilterBar()
        {
            var bar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = Theme.Paper
            };
            var buttons = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Paper,
                Padding = new Padding(12, 6, 12, 6)
            };
            _filterAll = FilterButton("All");
            _filterInStock = FilterButton("In stock");
            _filterSoldOut = FilterButton("Sold out");
            _filterAll.Click += (_, _) => SetLotFilter(LotFilter.All);
            _filterInStock.Click += (_, _) => SetLotFilter(LotFilter.InStock);
            _filterSoldOut.Click += (_, _) => SetLotFilter(LotFilter.SoldOut);
            buttons.Controls.Add(_filterSoldOut);
            buttons.Controls.Add(_filterInStock);
            buttons.Controls.Add(_filterAll);
            void LayoutFilters()
            {
                int x = buttons.Padding.Left;
                int y = buttons.Padding.Top;
                int h = Math.Max(24, buttons.ClientSize.Height - buttons.Padding.Vertical);
                foreach (var button in new[] { _filterAll, _filterInStock, _filterSoldOut })
                {
                    // A filter button can still be null if LayoutFilters runs before the bar is fully built.
                    if (button == null)
                        continue;
                    button.Height = h;
                    button.Location = new Point(x, y);
                    x += button.Width + 8;
                }
            }

            buttons.Resize += (_, _) => LayoutFilters();
            LayoutFilters();
            bar.Controls.Add(buttons);
            bar.Controls.Add(SectionBar("LOTS"));
            StyleFilterButtons();
            return bar;
        }

        /// <summary>Compact All / In stock / Sold out chip used on the lots filter bar.</summary>
        private Button FilterButton(string text)
        {
            var button = new Button
            {
                Text = text,
                AutoSize = true,
                MinimumSize = new Size(88, 28),
                TabStop = false
            };
            Theme.StyleOutlineButton(button);
            return button;
        }

        /// <summary>Apply All, In stock (remaining &gt; 0), or Sold out (remaining &lt;= 0) without scanning again.</summary>
        private void SetLotFilter(LotFilter filter)
        {
            _lotFilter = filter;
            StyleFilterButtons();
            LotSnap[] copy;
            lock (_lots)
                copy = _lots.Values.ToArray();
            foreach (var snap in copy)
                PaintLot(snap);
        }

        /// <summary>Gold the selected filter chip; outline the other two.</summary>
        private void StyleFilterButtons()
        {
            StyleFilterButton(_filterAll, _lotFilter == LotFilter.All);
            StyleFilterButton(_filterInStock, _lotFilter == LotFilter.InStock);
            StyleFilterButton(_filterSoldOut, _lotFilter == LotFilter.SoldOut);
        }

        private static void StyleFilterButton(Button? button, bool selected)
        {
            // Layout or a closed form can call this before the chips exist.
            if (button == null)
                return;
            // selected is true for the active All / In stock / Sold out chip so it reads as the current filter.
            if (selected)
                Theme.StyleGoldButton(button);
            // Inactive chips stay navy-outline so they still look clickable.
            else
                Theme.StyleOutlineButton(button);
        }

        /// <summary>True when the lot belongs on the grid for the current filter.</summary>
        private bool LotMatchesFilter(LotSnap snap)
        {
            decimal remain = snap.Purchased - snap.Sold;
            // In stock: still have pounds remaining on this lot snap.
            if (_lotFilter == LotFilter.InStock)
                return remain > 0;
            // Sold out: remaining is zero or negative (over sold).
            if (_lotFilter == LotFilter.SoldOut)
                return remain <= 0;
            return true;
        }

        /// <summary>Start the purchase/sales scan off the UI thread. Closing the form cancels it.</summary>
        private void StartLotsLoad()
        {
            _lotsLoad = new CancellationTokenSource();
            var token = _lotsLoad.Token;
            string code = _itemCode;
            string description = _itemDescription;
            _ = Task.Run(() => LoadLots(code, description, token), token);
        }

        /// <summary>
        /// Fold matching purchase and sale lines into lots. Match on Item Code, or Description if code is empty.
        /// Skip waiting-to-add rows only. Lots come from purchase PO #. A sale counts against a lot only when
        /// its Lot # or PO # matches that purchase PO. Remaining is purchased minus sold.
        /// </summary>
        private void LoadLots(string code, string description, CancellationToken token)
        {
            try
            {
                // Prefer Item Code. Description is only used when the inventory row has no code.
                // needle is that item code or description — the value used to scan purchases and sales.
                string column = code.Length > 0 ? "Item Code" : "Description";
                string needle = code.Length > 0 ? code : description;
                // No code and no description: there is nothing to match in Purchases or Sales.
                if (needle.Length == 0)
                    return;

                // Purchases create lots. Skip this table if the user cannot see Purchases.
                if (TableAccess.Can(TableAccess.Purchases))
                {
                    foreach (var purchase in DataFiles.ReadRecords(DataFiles.PurchaseSales))
                    {
                        token.ThrowIfCancellationRequested();
                        if (DataFiles.IsWaitingAdd(purchase))
                            continue;
                        if (!ItemMatches(purchase, column, needle))
                            continue;
                        string lot = DataFiles.GetRecord(purchase, "PO #").Trim();
                        decimal volume = DataFiles.ParseMoney(DataFiles.GetRecord(purchase, "Volume"));
                        string vendor = DataFiles.GetRecordAny(purchase, "Vendor", "Name");
                        AddPurchase(
                            lot,
                            vendor,
                            volume,
                            PurchaseDate(purchase),
                            LotExpiration(purchase),
                            DataFiles.GetRecord(purchase, "Price Paid / LB"),
                            DataFiles.IsYes(DataFiles.GetRecord(purchase, DataFiles.OverrideMinimumProfitColumn)));
                    }
                }

                // Sales only reduce lots that already exist from purchases.
                if (TableAccess.Can(TableAccess.Sales))
                {
                    foreach (var sale in DataFiles.ReadRecords(DataFiles.Sales))
                    {
                        token.ThrowIfCancellationRequested();
                        if (DataFiles.IsWaitingAdd(sale))
                            continue;
                        if (!ItemMatches(sale, column, needle))
                            continue;
                        decimal volume = DataFiles.ParseMoney(DataFiles.GetRecord(sale, "Volume"));
                        string so = DataFiles.GetRecord(sale, "SO #").Trim();
                        string sell = DataFiles.GetRecord(sale, "Sell Price / LB");
                        // PO # is the purchase lot. Lot # is only a fallback for old rows.
                        if (!AddSale(DataFiles.GetRecord(sale, "PO #"), volume, so, sell))
                            AddSale(DataFiles.GetRecord(sale, "Lot #"), volume, so, sell);
                    }
                }
            }
            // Form closed (or otherwise cancelled) while the scan was running.
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                QueueLotsPaint(immediate: true, done: true);
            }
        }

        /// <summary>True when this purchase/sale row is this item (trimmed, case-insensitive).</summary>
        private static bool ItemMatches(Dictionary<string, string> row, string column, string needle)
        {
            string cell = DataFiles.GetRecord(row, column).Trim();
            if (cell.Equals(needle, StringComparison.OrdinalIgnoreCase))
                return true;
            // Old rows sometimes put the code in Description when Item Code was blank or padded.
            if (column.Equals("Item Code", StringComparison.OrdinalIgnoreCase))
            {
                string code = cell.Replace(" ", "");
                string want = needle.Replace(" ", "");
                if (want.Length > 0 && code.Equals(want, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Agreement, ship, or arrival date from a purchase row, formatted for the lots grid.</summary>
        private static string PurchaseDate(Dictionary<string, string> purchase)
        {
            string raw = DataFiles.GetRecordAny(
                purchase,
                "Agreement Date",
                "Ship Date",
                "Arrival Date");
            if (raw.Length == 0)
                return "";
            return DateTime.TryParse(raw, out var date) ? date.ToString("MM/dd/yyyy") : raw;
        }

        /// <summary>Expiration typed on the purchase line, or the older computed sale-by for frozen lots.</summary>
        private string LotExpiration(Dictionary<string, string> purchase)
        {
            string stored = DataFiles.GetRecord(purchase, DataFiles.SaleByDateColumn).Trim();
            if (stored.Length > 0)
                return DateTime.TryParse(stored, out var date) ? date.ToString("MM/dd/yyyy") : stored;
            if (!_itemFrozen)
                return "";
            return DataFiles.SaleByDateForItem(
                DataFiles.GetRecord(purchase, "Item Code"),
                DataFiles.GetRecord(purchase, "Agreement Date"),
                DataFiles.GetRecord(purchase, "Ship Date"),
                DataFiles.GetRecord(purchase, "Arrival Date"));
        }

        /// <summary>Add purchase Volume onto the PO lot. Vendor is kept from the first purchase on that lot.</summary>
        private void AddPurchase(
            string lot,
            string vendor,
            decimal volume,
            string purchasedDate,
            string saleByDate,
            string pricePerLb,
            bool overrideMinProfit)
        {
            // Blank PO numbers share one bucket so they still show on the grid.
            // key is the normalized PO # used to look up this lot's snap (totals).
            string key = lot.Length > 0 ? DataFiles.NormalizePo(lot) : "(no lot)";
            bool isNew;
            lock (_lots)
            {
                isNew = !_lots.ContainsKey(key);
                // First purchase line on this PO creates the lot snap (purchased/sold/vendor totals).
                if (!_lots.TryGetValue(key, out var snap))
                {
                    snap = new LotSnap
                    {
                        Key = key,
                        Lot = lot.Length > 0 ? lot : "(no lot)",
                        SalesBySo = new Dictionary<string, SaleSnap>(StringComparer.OrdinalIgnoreCase)
                    };
                    _lots[key] = snap;
                }

                snap.Purchased += Qty(volume);
                // Keep the vendor from the first purchase on this PO.
                if (snap.Vendor.Length == 0)
                    snap.Vendor = vendor;
                if (snap.PurchasedDate.Length == 0 && purchasedDate.Length > 0)
                    snap.PurchasedDate = purchasedDate;
                if (snap.SaleByDate.Length == 0 && saleByDate.Length > 0)
                    snap.SaleByDate = saleByDate;
                if (snap.PricePerLb.Length == 0 && pricePerLb.Trim().Length > 0)
                    snap.PricePerLb = pricePerLb.Trim();
                if (overrideMinProfit)
                    snap.OverrideMinProfit = true;
            }

            QueueLotsPaint(immediate: isNew, done: false);
        }

        /// <summary>
        /// Add sale Volume onto an existing purchase lot and remember SO # : lbs for the expand list.
        /// Returns false if this number is not a purchase PO for the item.
        /// </summary>
        private bool AddSale(string lot, decimal volume, string soNumber, string sellPricePerLb)
        {
            lot = (lot ?? "").Trim();
            // No lot/PO on the sale, so it cannot match a purchase PO.
            if (lot.Length == 0)
                return false;

            // key is the normalized PO # used to find the lot snap.
            string key = DataFiles.NormalizePo(lot);
            // NormalizePo can still yield empty (whitespace-only lot); that cannot match a purchase PO.
            if (key.Length == 0)
                return false;

            bool firstSale;
            lock (_lots)
            {
                // Only count the sale if this number is already a purchase PO for the item.
                if (!_lots.TryGetValue(key, out var snap))
                    return false;

                firstSale = snap.Sold == 0;
                volume = Qty(volume);
                snap.Sold += volume;
                // Zero-pound lines are noise and should not appear in the expand list.
                if (volume != 0)
                {
                    string so = (soNumber ?? "").Trim();
                    // A volume-looking SO # is leftover float text, not an order number.
                    if (so.Length == 0 || LooksLikeFloatDust(so))
                        so = "—";
                    // First lbs for this SO # on the lot: start the expand-list bucket at 0 before adding volume.
                    if (!snap.SalesBySo.TryGetValue(so, out var saleSnap) || saleSnap == null)
                    {
                        saleSnap = new SaleSnap();
                        snap.SalesBySo[so] = saleSnap;
                    }

                    saleSnap.Lbs += volume;
                    if (saleSnap.PricePerLb.Length == 0 && (sellPricePerLb ?? "").Trim().Length > 0)
                        saleSnap.PricePerLb = sellPricePerLb.Trim();
                }
            }

            QueueLotsPaint(immediate: firstSale, done: false);
            return true;
        }

        /// <summary>
        /// Push the current lots onto the grid. New lots paint immediately; later updates wait 50ms so the UI is not flooded.
        /// </summary>
        private void QueueLotsPaint(bool immediate, bool done)
        {
            // done is true when the purchase/sales scan finished; later Paint() calls FinishLotsLoad.
            if (done)
                _lotsDone = true;
            int now = Environment.TickCount;
            // Skip extra paints unless this is a new lot, the scan finished, or 50ms have passed.
            if (!immediate && !done && now - _lotsPaintedAt < 50)
                return;
            _lotsPaintedAt = now;

            LotSnap[] copy;
            lock (_lots)
                copy = _lots.Values.ToArray();

            void Paint()
            {
                // Form or grid may have closed while this paint was queued.
                if (IsDisposed || _lotsGrid == null || _lotsGrid.IsDisposed)
                    return;
                foreach (var snap in copy)
                    PaintLot(snap);
                // _lotsDone is set when the scan finished so the spinner hides after this last paint.
                if (_lotsDone)
                    FinishLotsLoad();
            }

            // Do not BeginInvoke onto a disposed form.
            if (IsDisposed)
                return;
            // Background thread must marshal to the UI thread.
            if (InvokeRequired)
                BeginInvoke(Paint);
            // Already on the UI thread (e.g. a filter refresh): paint immediately.
            else
                Paint();
        }

        /// <summary>Insert or refresh one grid row. Remaining is purchased minus sold.</summary>
        private void PaintLot(LotSnap snap)
        {
            // snap is this lot's totals; skip if the grid was torn down with the form.
            if (_lotsGrid == null)
                return;
            string key = snap.Key.Length > 0 ? snap.Key : "(no lot)";
            decimal remain = snap.Purchased - snap.Sold;
            object[] cells =
            {
                snap.Lot,
                snap.Vendor.Length > 0 ? snap.Vendor : "—",
                Lbs(snap.Purchased),
                Lbs(snap.Sold),
                Lbs(remain),
                snap.PricePerLb.Length > 0 ? MoneyFormat.Display(snap.PricePerLb) : "—",
                snap.OverrideMinProfit,
                snap.PurchasedDate.Length > 0 ? snap.PurchasedDate : "—",
                snap.SaleByDate.Length > 0 ? snap.SaleByDate : "—"
            };
            // Update the existing grid row when this lot (normalized PO `key`) was already drawn.
            if (_lotRows.TryGetValue(key, out int index) && index < _lotsGrid.Rows.Count)
            {
                var row = _lotsGrid.Rows[index];
                for (int i = 0; i < cells.Length; i++)
                    row.Cells[i].Value = cells[i];
            }
            // New lot: append a purchase row and remember its index under `key`.
            else
            {
                int added = _lotsGrid.Rows.Add(cells);
                _lotRows[key] = added;
            }

            // Apply filter visibility, Tag (`lot:` vs later `sale:`), and expand/collapse on the purchase row.
            if (_lotRows.TryGetValue(key, out int rowIndex) && rowIndex < _lotsGrid.Rows.Count)
            {
                bool visible = LotMatchesFilter(snap);
                _lotsGrid.Rows[rowIndex].Visible = visible;
                _lotsGrid.Rows[rowIndex].Tag = "lot:" + key;
                // Hidden lots should not keep an open sales list.
                if (!visible)
                    CollapseLotSales(key);
                // Still expanded: rebuild the SO # / vendor / lbs rows so lbs stay current while the scan runs.
                else if (_expandedLots.Contains(key))
                    RefreshLotSales(key);
            }
        }

        /// <summary>Save Override min. profit onto the purchase lot. Sale expand rows cannot toggle it.</summary>
        private void OnOverrideMinProfitClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (_lotsGrid == null || e.RowIndex < 0 || e.ColumnIndex < 0)
                return;
            if (_lotsGrid.Columns[e.ColumnIndex].Name != "OverrideMinProfit")
                return;
            string? tag = _lotsGrid.Rows[e.RowIndex].Tag as string;
            if (tag == null || !tag.StartsWith("lot:", StringComparison.Ordinal))
                return;
            _lotsGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            object formatted = _lotsGrid.Rows[e.RowIndex].Cells[e.ColumnIndex].EditedFormattedValue;
            bool on = formatted is bool flag ? flag : true.Equals(formatted);
            string key = tag.Substring(4);
            lock (_lots)
            {
                if (_lots.TryGetValue(key, out var snap))
                    snap.OverrideMinProfit = on;
            }

            var result = DataFiles.SetLotMinimumProfitOverride(
                key == "(no lot)" ? "" : key,
                _itemCode,
                on);
            if (!result.Ok)
                ToastAlert.Error(this, result.Message);
        }

        /// <summary>Left-click a purchase lot to expand or collapse its sales. Ignore double-click and sale lines.</summary>
        private void OnLotRowClick(object? sender, DataGridViewCellMouseEventArgs e)
        {
            // Only a single left-click on a data row toggles expand; ignore header, right-click, and double-click.
            if (e.Button != MouseButtons.Left || e.Clicks != 1 || e.RowIndex < 0 || _lotsGrid == null)
                return;
            if (_lotsGrid.Columns[e.ColumnIndex].Name == "OverrideMinProfit")
                return;
            // Tag is "lot:<normalized PO>" on purchase rows and "sale:<normalized PO>" on inserted SO lines.
            string? tag = _lotsGrid.Rows[e.RowIndex].Tag as string;
            // Sale lines (tag starts with sale:) are not themselves expandable.
            if (tag != null && tag.StartsWith("sale:", StringComparison.Ordinal))
                return;
            string key = tag != null && tag.StartsWith("lot:", StringComparison.Ordinal)
                ? tag.Substring(4)
                : "";
            // Missing or unknown Tag: not a purchase-lot row, so a click should not expand anything.
            if (key.Length == 0)
                return;
            // Already expanded: a second click collapses the SO # / vendor / lbs rows under this lot.
            if (_expandedLots.Contains(key))
                CollapseLotSales(key);
            // Not expanded: insert those sale rows under the purchase lot.
            else
                ExpandLotSales(key);
        }

        /// <summary>Insert sale rows under the purchase lot: SO # in Lot, vendor in Vendor, lbs in Sold.</summary>
        private void ExpandLotSales(string key)
        {
            // `parent` here is the DataGridView ROW INDEX of the purchase lot, not WinForms Control.Parent.
            // `key` is the normalized PO. Sale lines are inserted at parent+1 so they sit under that lot row.
            if (_lotsGrid == null || !_lotRows.TryGetValue(key, out int parent) || parent < 0)
                return;
            CollapseLotSales(key);
            List<KeyValuePair<string, SaleSnap>> sales;
            string vendor;
            lock (_lots)
            {
                // snap is this lot's totals; skip if the scan dropped the PO before expand ran.
                if (!_lots.TryGetValue(key, out var snap))
                    return;
                vendor = snap.Vendor.Trim();
                sales = snap.SalesBySo
                    .Where(pair => Qty(pair.Value.Lbs) != 0)
                    .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            // No sales yet, so there is nothing to list under the PO.
            if (sales.Count == 0)
                return;

            // Blank vendor on the lot snap: sale rows still need a Vendor cell, so show an em dash.
            if (vendor.Length == 0)
                vendor = "—";
            int insertAt = parent + 1;
            foreach (var pair in sales)
            {
                int index = insertAt;
                // Lot / Vendor / Sold already exist on the parent row; reuse them for SO #, vendor, and lbs.
                _lotsGrid.Rows.Insert(
                    index,
                    pair.Key,
                    vendor,
                    "",
                    Lbs(pair.Value.Lbs),
                    "",
                    pair.Value.PricePerLb.Length > 0
                        ? MoneyFormat.Display(pair.Value.PricePerLb)
                        : "—",
                    false,
                    "",
                    "");
                var row = _lotsGrid.Rows[index];
                // Tag "sale:<normalized PO>" marks this as an expand line so clicks do not toggle another lot.
                row.Tag = "sale:" + key;
                row.DefaultCellStyle.ForeColor = Theme.Muted;
                row.DefaultCellStyle.SelectionForeColor = Theme.Muted;
                row.Cells[0].Style.Padding = new Padding(28, 0, 8, 0);
                row.Cells["OverrideMinProfit"].ReadOnly = true;
                insertAt++;
            }

            ShiftLotRows(parent, sales.Count);
            _expandedLots.Add(key);
        }

        /// <summary>Remove the SO # : lbs rows under this purchase lot.</summary>
        private void CollapseLotSales(string key)
        {
            // `parent` is again the purchase lot's grid row index (not a WinForms parent control).
            // `key` is the normalized PO used to find that row. If the row is gone, just drop the expanded flag.
            if (_lotsGrid == null || !_lotRows.TryGetValue(key, out int parent))
            {
                _expandedLots.Remove(key);
                return;
            }

            int removed = 0;
            int i = parent + 1;
            while (i < _lotsGrid.Rows.Count)
            {
                string? tag = _lotsGrid.Rows[i].Tag as string;
                // Stop at the next purchase lot or a sale list that belongs to another PO.
                if (tag == null || !tag.Equals("sale:" + key, StringComparison.OrdinalIgnoreCase))
                    break;
                _lotsGrid.Rows.RemoveAt(i);
                removed++;
            }

            // Shift later purchase-row indexes back up only when sale lines were actually deleted.
            if (removed > 0)
                ShiftLotRows(parent, -removed);
            _expandedLots.Remove(key);
        }

        /// <summary>Rebuild an open sales list so lbs stay current while the scan is still running.</summary>
        private void RefreshLotSales(string key)
        {
            // Only rebuild the SO list when this lot (normalized PO `key`) is currently expanded.
            if (!_expandedLots.Contains(key))
                return;
            ExpandLotSales(key);
        }

        /// <summary>Keep purchase-row indexes correct after inserting or removing sale lines.</summary>
        private void ShiftLotRows(int afterIndex, int delta)
        {
            foreach (var lotKey in _lotRows.Keys.ToList())
            {
                // Purchase rows after the insert/remove point (`parent`) must move by delta so indexes stay aligned.
                if (_lotRows[lotKey] > afterIndex)
                    _lotRows[lotKey] += delta;
            }
        }

        /// <summary>Hide the spinner and restore full-contrast grid colors when the scan finishes.</summary>
        private void FinishLotsLoad()
        {
            // Hide the wait spinner once the scan has a final paint.
            if (_lotsSpinner != null)
                _lotsSpinner.Visible = false;
            // Restore full-contrast grid colors now that rows are no longer streaming in.
            if (_lotsGrid != null)
                FadeLotsGrid(false);
            RefreshFilterCounts();
        }

        /// <summary>Show how many lots sit in each filter bucket after the scan finishes.</summary>
        private void RefreshFilterCounts()
        {
            int all = 0;
            int inStock = 0;
            int soldOut = 0;
            lock (_lots)
            {
                foreach (var snap in _lots.Values)
                {
                    all++;
                    // snap.Purchased - snap.Sold > 0 means pounds are still on hand (In stock filter).
                    if (snap.Purchased - snap.Sold > 0)
                        inStock++;
                    // Remaining is zero or negative (sold out / over sold) for the Sold out filter.
                    else
                        soldOut++;
                }
            }

            // Chips may not exist if the filter bar was never built; skip rather than NRE.
            if (_filterAll != null)
                _filterAll.Text = all == 0 ? "All" : "All (" + all + ")";
            // Same guard for the In stock chip.
            if (_filterInStock != null)
                _filterInStock.Text = inStock == 0 ? "In stock" : "In stock (" + inStock + ")";
            // Same guard for the Sold out chip.
            if (_filterSoldOut != null)
                _filterSoldOut.Text = soldOut == 0 ? "Sold out" : "Sold out (" + soldOut + ")";
        }

        /// <summary>Muted colors while rows are still arriving; normal theme when done.</summary>
        private void FadeLotsGrid(bool fade)
        {
            // Grid is created in BuildItemLotsTable; skip if this is not an inventory details view.
            if (_lotsGrid == null)
                return;
            Theme.FadeGrid(_lotsGrid, fade);
        }

        /// <summary>Weights are stored to three decimals so remaining is not 0.04999999999999982.</summary>
        private static decimal Qty(decimal value) =>
            decimal.Round(value, 3, MidpointRounding.AwayFromZero);

        /// <summary>Format pounds for the lots grid, keeping trailing zeros off.</summary>
        private static string Lbs(decimal value) =>
            Qty(value).ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>True when a supposed SO # is actually a raw floating-point volume string.</summary>
        private static bool LooksLikeFloatDust(string text)
        {
            // Float leftovers always have a decimal point and a long digit run; short SO numbers are real.
            if (text.IndexOf('.') < 0 || text.Length < 10)
                return false;
            return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out _);
        }

        private enum LotFilter
        {
            All,
            InStock,
            SoldOut
        }

        /// <summary>One PO lot's running totals while the scan is running. Key is the normalized PO #.</summary>
        private sealed class LotSnap
        {
            /// <summary>Normalized PO # used as the dictionary key (or "(no lot)").</summary>
            public string Key { get; set; } = "";
            /// <summary>Display PO # shown in the Lot (PO #) column.</summary>
            public string Lot { get; set; } = "";
            /// <summary>Vendor kept from the first purchase on this PO.</summary>
            public string Vendor { get; set; } = "";
            /// <summary>Agreement, ship, or arrival date from the first purchase on this PO.</summary>
            public string PurchasedDate { get; set; } = "";
            /// <summary>Frozen sale-by / anniversary date for this lot.</summary>
            public string SaleByDate { get; set; } = "";
            /// <summary>Price Paid / LB from the first purchase on this PO.</summary>
            public string PricePerLb { get; set; } = "";
            /// <summary>True when this PO may sell below the item minimum profit.</summary>
            public bool OverrideMinProfit { get; set; }
            /// <summary>Pounds purchased onto this lot (shown as Volume).</summary>
            public decimal Purchased { get; set; }
            /// <summary>Pounds sold off this lot (only sales whose PO/Lot # matches this purchase PO).</summary>
            public decimal Sold { get; set; }
            /// <summary>SO # → lbs and sell price, used to insert expand rows under the purchase lot.</summary>
            public Dictionary<string, SaleSnap> SalesBySo { get; set; } =
                new(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>One sales-order line under a purchase lot.</summary>
        private sealed class SaleSnap
        {
            public decimal Lbs { get; set; }
            public string PricePerLb { get; set; } = "";
        }

        /// <summary>Navy section bar plus a compact labeled field table, docked to the top.</summary>
        private CardPanel LabeledFieldsCard(
            string title,
            List<KeyValuePair<string, string>> fields,
            string captionTitle,
            int columns,
            int height)
        {
            var card = new CardPanel
            {
                Dock = DockStyle.Top,
                Height = height,
                Padding = new Padding(1)
            };
            var body = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(8, 6, 8, 6)
            };
            var table = FieldTable(fields, captionTitle, columns, compact: true, editCategory: false);
            table.Dock = DockStyle.Fill;
            body.Controls.Add(table);
            card.Controls.Add(body);
            card.Controls.Add(SectionBar(title));
            return card;
        }

        /// <summary>Navy caption bar used above order, party, and item cards.</summary>
        private static Panel SectionBar(string title)
        {
            var bar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 28,
                BackColor = Theme.Navy
            };
            bar.Controls.Add(new Label
            {
                Text = title,
                Dock = DockStyle.Fill,
                Font = Theme.Caption,
                ForeColor = Theme.HeaderText,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0)
            });
            return bar;
        }

        /// <summary>Invoice fields on top, bank statements matched in Receive Payment below.</summary>
        private Control BuildInvoiceBody(Dictionary<string, string> record)
        {
            var split = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Cream,
                Padding = new Padding(20, 12, 20, 8)
            };

            _statementsGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToOrderColumns = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };
            Theme.StyleGrid(_statementsGrid);
            BankFeed.EnsureInvoiceColumns(_statementsGrid);
            var statementsCard = new CardPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(1)
            };
            statementsCard.Controls.Add(_statementsGrid);
            statementsCard.Controls.Add(SectionBar("BANK STATEMENTS"));

            var fields = OrderedFields("Invoice", record);
            int rows = Math.Max(1, (fields.Count + 2) / 3);
            _invoiceFieldsCard = LabeledFieldsCard(
                "INVOICE",
                fields,
                "Invoice",
                3,
                28 + 16 + rows * 40);

            split.Controls.Add(statementsCard);
            split.Controls.Add(_invoiceFieldsCard);
            _invoiceSplit = split;
            string number = DataFiles.GetRecord(record, "Invoice #").Trim();
            BankFeed.BindUnmatchMenu(_statementsGrid, number, RefreshInvoiceAfterUnmatch);
            return split;
        }

        /// <summary>Read tagged bank lines on a worker so opening an invoice stays responsive.</summary>
        private void StartStatementsLoad()
        {
            if (_statementsGrid == null)
                return;
            _statementsLoad?.Cancel();
            _statementsLoad = new CancellationTokenSource();
            var token = _statementsLoad.Token;
            string number = DataFiles.GetRecord(_sourceRecord, "Invoice #").Trim();
            Theme.FadeGrid(_statementsGrid, true);
            Task.Run(() =>
            {
                List<Dictionary<string, string>> rows;
                try
                {
                    token.ThrowIfCancellationRequested();
                    rows = BankFeed.TransactionsForInvoice(number);
                }
                catch
                {
                    rows = new List<Dictionary<string, string>>();
                }

                void Apply()
                {
                    if (IsDisposed || _statementsGrid == null || _statementsGrid.IsDisposed)
                        return;
                    BankFeed.FillStatementRows(
                        _statementsGrid,
                        rows,
                        vendor: false,
                        "No bank statements linked. Receive Payment to match statements.");
                    Theme.FadeGrid(_statementsGrid, false);
                }

                if (IsHandleCreated)
                    BeginInvoke(Apply);
                else
                    HandleCreated += (_, _) => Apply();
            }, token);
        }

        /// <summary>Reload Paid / Outstanding and the statements list after Unmatch payment.</summary>
        private void RefreshInvoiceAfterUnmatch()
        {
            string number = DataFiles.GetRecord(_sourceRecord, "Invoice #").Trim();
            var fresh = DataFiles.FindInvoice(number);
            // Invoice still exists: copy live Paid / Outstanding / Status onto this details view.
            if (fresh != null)
            {
                foreach (var pair in fresh)
                    _sourceRecord[pair.Key] = pair.Value;
            }

            if (_receivePayment != null)
                _receivePayment.Enabled = DataFiles.CanMatchInvoicePayment(_sourceRecord);

            if (_invoiceSplit != null && _invoiceFieldsCard != null)
            {
                var fields = OrderedFields("Invoice", _sourceRecord);
                int rows = Math.Max(1, (fields.Count + 2) / 3);
                var next = LabeledFieldsCard(
                    "INVOICE",
                    fields,
                    "Invoice",
                    3,
                    28 + 16 + rows * 40);
                _invoiceSplit.Controls.Remove(_invoiceFieldsCard);
                _invoiceFieldsCard.Dispose();
                _invoiceFieldsCard = next;
                _invoiceSplit.Controls.Add(next);
            }

            StartStatementsLoad();
        }

        /// <summary>Scrollable two-column field list for invoices and other non-order rows.</summary>
        private Control BuildFieldBody(string title, Dictionary<string, string> record)
        {
            var scroller = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Theme.Cream,
                Padding = new Padding(20, 16, 8, 16)
            };
            var card = new CardPanel
            {
                Dock = DockStyle.Top,
                Padding = new Padding(12, 16, 12, 16)
            };
            var fields = OrderedFields(title, record);
            var grid = FieldTable(fields, title, columns: 2, compact: false, editCategory: IsBanking(title, _table));
            card.Controls.Add(grid);
            card.Height = Math.Max(200, 48 + ((fields.Count + 1) / 2) * 58);
            scroller.Resize += (_, _) =>
                card.Width = Math.Max(280, scroller.ClientSize.Width - 28);
            scroller.Controls.Add(card);
            return scroller;
        }

        /// <summary>Read-only items grid for a PO, highlighting the row that was clicked.</summary>
        private static DataGridView MakeItemsGrid(
            bool purchase,
            List<Dictionary<string, string>> lines,
            Dictionary<string, string> clicked)
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToOrderColumns = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoGenerateColumns = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            Theme.StyleGrid(grid);
            grid.ColumnHeadersHeight = 32;
            grid.RowTemplate.Height = 30;

            // Purchases show cost columns (price paid, total cost).
            if (purchase)
            {
                AddCol(grid, "Item Code", 90);
                AddCol(grid, "Description", 180, fill: 180);
                AddCol(grid, "COO", 50);
                AddCol(grid, DataFiles.SaleByDateColumn, 90);
                grid.Columns[DataFiles.SaleByDateColumn].HeaderText = "Expiration Date";
                AddCol(grid, "Pack Size", 70);
                AddCol(grid, "CS", 50);
                AddCol(grid, "Volume", 70);
                AddCol(grid, "Price Paid / LB", 90);
                AddCol(grid, "Total Cost / LB", 90);
                AddCol(grid, "Total Cost", 80);
            }
            // Sales show Lot #, sell price, and amount instead of purchase costs.
            else
            {
                AddCol(grid, "Item Code", 90);
                AddCol(grid, "Lot #", 90);
                AddCol(grid, "Description", 180, fill: 180);
                AddCol(grid, "COO", 50);
                AddCol(grid, "Pack Size", 70);
                AddCol(grid, "CS", 50);
                AddCol(grid, "Volume", 70);
                AddCol(grid, "Sell Price / LB", 90);
                AddCol(grid, "Amount", 80);
            }

            string clickedItem = DataFiles.GetRecord(clicked, "Item Code");
            string clickedLot = DataFiles.SaleLot(clicked);
            int select = -1;
            foreach (var line in lines)
            {
                var values = new List<object>();
                foreach (DataGridViewColumn col in grid.Columns)
                {
                    string key = col.Name;
                    string value = key.Equals("Lot #", StringComparison.OrdinalIgnoreCase)
                        ? DataFiles.SaleLot(line)
                        : DataFiles.GetRecord(line, key);
                    if (purchase &&
                        key.Equals(DataFiles.SaleByDateColumn, StringComparison.OrdinalIgnoreCase) &&
                        NumericDateBox.TryParseCell(value, out var expiration))
                        value = expiration.ToString("MM/dd/yyyy");
                    values.Add(string.IsNullOrWhiteSpace(value) ? "—" : value);
                }

                int index = grid.Rows.Add(values.ToArray());
                bool sameItem = clickedItem.Length > 0 &&
                    DataFiles.GetRecord(line, "Item Code")
                        .Equals(clickedItem, StringComparison.OrdinalIgnoreCase);
                bool sameLot = !purchase &&
                    (clickedLot.Length == 0 ||
                     DataFiles.SaleLot(line).Equals(clickedLot, StringComparison.OrdinalIgnoreCase));
                // Highlight the clicked product so the user can see which line they opened.
                if (sameItem && (purchase || sameLot) && select < 0)
                    select = index;
            }

            // select is the first line matching the clicked item (and lot on sales); highlight it if found.
            if (select >= 0 && select < grid.Rows.Count)
            {
                grid.ClearSelection();
                grid.Rows[select].Selected = true;
            }

            return grid;
        }

        /// <summary>Add a fill-weighted, non-sortable text column to a details grid.</summary>
        private static void AddCol(DataGridView grid, string name, int width, int fill = 0)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = name,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                FillWeight = fill > 0 ? fill : width,
                MinimumWidth = 48,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
        }

        /// <summary>Order-header fields for a purchase or sale, including record status.</summary>
        private static List<KeyValuePair<string, string>> HeaderFields(
            bool purchase,
            Dictionary<string, string> record)
        {
            string[] keys = purchase
                ? new[]
                {
                    "PO #", "Location", "Status",
                    "Agreement Date", "Expected Ship Date", "Ship Date",
                    "Arrival Date", "Vendor Due Date",
                    "Forwarder", "Logistics", DataFiles.FreightCompanyColumn, DataFiles.FreightTermsColumn,
                    "Overhead / LB", "Freight / LB", "Forwarder / LB", "Other",
                    DataFiles.RecordStatus
                }
                : new[]
                {
                    "PO #", "SO #", "Status",
                    "Ship Date", "Due Date", DataFiles.PaymentTermColumn, "Invoice #",
                    "Paid", DataFiles.FreightCompanyColumn, DataFiles.FreightTermsColumn,
                    "Overhead / LB", "Freight / LB", "Other",
                    DataFiles.RecordStatus
                };

            var list = new List<KeyValuePair<string, string>>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in keys)
            {
                // Skip duplicate headings if the preferred list repeats a column.
                if (!used.Add(key))
                    continue;
                string value;
                if (key.Equals("Other", StringComparison.OrdinalIgnoreCase))
                {
                    value = DataFiles.OtherChargesDisplay(record);
                    if (value.Length == 0)
                        value = DataFiles.GetRecord(record, "Other / LB");
                }
                else if (key.Equals(DataFiles.RecordStatus, StringComparison.OrdinalIgnoreCase))
                    value = DataFiles.StatusOf(record);
                else
                    value = DataFiles.GetRecord(record, key);
                if (key.Equals("Other", StringComparison.OrdinalIgnoreCase) && value.Length == 0)
                    continue;
                list.Add(new KeyValuePair<string, string>(key, value));
            }

            return list;
        }

        /// <summary>Vendor or customer identity fields, filled from the party table when found.</summary>
        private static List<KeyValuePair<string, string>> PartyFields(
            bool purchase,
            Dictionary<string, string> order)
        {
            string code = purchase
                ? DataFiles.GetRecord(order, "Vendor Code")
                : DataFiles.GetRecord(order, "Customer Code");
            string name = purchase
                ? DataFiles.GetRecord(order, "Vendor")
                : DataFiles.GetRecord(order, "Customer");
            var party = FindParty(
                    purchase ? DataFiles.Vendors : DataFiles.Customers,
                    code,
                    name)
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string[] keys = purchase
                ? new[]
                {
                    "Code", "Name", "Company",
                    "Type", "Terms", "Phone",
                    "Contact Name", "Current Balance"
                }
                : new[]
                {
                    "Code", "Name", "Company",
                    "Terms", "Phone", "Contact Name",
                    "Email", "Current Balance"
                };

            string partyCode = DataFiles.GetRecord(party, "Code").Trim();
            if (partyCode.Length == 0)
                partyCode = code;
            string partyName = DataFiles.PartyCompanyName(party);
            if (partyName.Length == 0)
                partyName = name;
            var storedParty = party.Count > 0 ? party : null;
            string partyBalance = purchase
                ? MoneyFormat.Display(DataFiles.VendorCurrentBalance(
                    partyCode,
                    partyName,
                    DataFiles.PartyDba(party),
                    storedParty))
                : MoneyFormat.Display(DataFiles.CustomerCurrentBalance(
                    partyCode,
                    partyName,
                    DataFiles.PartyDba(party),
                    storedParty));
            var list = new List<KeyValuePair<string, string>>();
            foreach (var key in keys)
            {
                string value = key.Equals("Current Balance", StringComparison.OrdinalIgnoreCase)
                    ? partyBalance
                    : DataFiles.GetRecord(party, key);
                // Party table may be missing; fall back to the order row for code, name, and terms.
                if (value.Length == 0)
                {
                    // Code on the party card comes from Vendor Code / Customer Code on the order.
                    if (key.Equals("Code", StringComparison.OrdinalIgnoreCase))
                        value = code;
                    // Name comes from Vendor / Customer on the order when the party row is missing.
                    else if (key.Equals("Name", StringComparison.OrdinalIgnoreCase))
                        value = name;
                    else if (key.Equals("Terms", StringComparison.OrdinalIgnoreCase))
                        value = "";
                }

                list.Add(new KeyValuePair<string, string>(DataFiles.DisplayPartyColumn(key), value));
            }

            return list;
        }

        /// <summary>Find a customer or vendor by code first, then by name.</summary>
        private static Dictionary<string, string>? FindParty(string table, string code, string name)
        {
            code = (code ?? "").Trim();
            name = (name ?? "").Trim();
            // Both identifiers blank: there is no customer/vendor to look up.
            if (code.Length == 0 && name.Length == 0)
                return null;

            Dictionary<string, string>? byName = null;
            foreach (var record in DataFiles.VisibleRecords(table))
            {
                string recCode = DataFiles.GetRecord(record, "Code").Trim();
                // Codes are unique; return immediately on a code hit.
                if (code.Length > 0 &&
                    recCode.Equals(code, StringComparison.OrdinalIgnoreCase))
                    return record;
                // Keep the first name match in case no code matches.
                if (byName == null && DataFiles.PartyNameEquals(record, name))
                    byName = record;
            }

            return byName;
        }

        /// <summary>Lay out labeled cells in columns, giving wide fields such as Address a full row.</summary>
        private TableLayoutPanel FieldTable(
            List<KeyValuePair<string, string>> fields,
            string title,
            int columns,
            bool compact,
            bool editCategory)
        {
            columns = Math.Max(1, columns);
            var grid = new TableLayoutPanel
            {
                ColumnCount = columns,
                RowCount = 1,
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            for (int i = 0; i < columns; i++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            int col = 0;
            int row = 0;
            foreach (var pair in fields)
            {
                bool wide = !compact && IsWide(pair.Key);
                // Wide fields start on their own row so Address/Notes are not squeezed.
                if (wide && col != 0)
                {
                    col = 0;
                    row++;
                    grid.RowCount = row + 1;
                    grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                }

                while (grid.RowCount <= row)
                {
                    grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    grid.RowCount++;
                }

                Control cell = editCategory &&
                               pair.Key.Equals(BankFeed.CategoryColumn, StringComparison.OrdinalIgnoreCase)
                    ? CategoryComboCell(pair.Value)
                    : FieldCell(DisplayCaption(title, pair.Key), pair.Value, compact, pair.Key);
                grid.Controls.Add(cell, wide ? 0 : col, row);
                // Wide fields (Address, Notes, …) span every column and consume a full row.
                if (wide)
                {
                    grid.SetColumnSpan(cell, columns);
                    col = 0;
                    row++;
                }
                // Compact/narrow fields share a row until `columns` is filled.
                else
                {
                    col++;
                    // Wrap to the next row after the last column.
                    if (col >= columns)
                    {
                        col = 0;
                        row++;
                    }
                }
            }

            return grid;
        }

        /// <summary>Top title bar with gold accent used by every details popup.</summary>
        private Panel Chrome(string title, string subtitleText)
        {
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
            var titleLabel = new Label
            {
                Text = title,
                Dock = DockStyle.Top,
                Height = 36,
                Font = Theme.PageTitle,
                ForeColor = Theme.Navy,
                TextAlign = ContentAlignment.BottomLeft
            };
            var subtitle = new Label
            {
                Text = subtitleText,
                Dock = DockStyle.Top,
                Height = 22,
                Font = Theme.Small,
                ForeColor = Theme.Muted,
                TextAlign = ContentAlignment.TopLeft
            };
            header.Controls.Add(subtitle);
            header.Controls.Add(titleLabel);
            header.Controls.Add(gold);
            return header;
        }

        /// <summary>Close button docked at the bottom of the popup; editable records also have Edit.</summary>
        private Panel Footer()
        {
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
                BackColor = Theme.Paper,
                Padding = new Padding(20, 12, 20, 12)
            };
            footer.Paint += (_, e) =>
            {
                using var line = new SolidBrush(Theme.Gold);
                e.Graphics.FillRectangle(line, 0, 0, footer.Width, 2);
            };
            footer.Controls.Add(close);

            string? editText = EditCaption();
            if (editText != null)
            {
                _editSource = new Button
                {
                    Text = editText,
                    Size = new Size(150, 34)
                };
                Theme.StyleGoldButton(_editSource);
                _editSource.Click += (_, _) => EditSource();
                footer.Controls.Add(_editSource);
            }

            if (IsInvoice(_heading, _table))
            {
                _receivePayment = new Button
                {
                    Text = "Receive Payment",
                    Size = new Size(150, 34)
                };
                Theme.StyleGoldButton(_receivePayment);
                _receivePayment.Enabled = DataFiles.CanMatchInvoicePayment(_sourceRecord);
                _receivePayment.Click += (_, _) =>
                {
                    // Payment was saved: close details so the grid shows the new remaining.
                    if (ReceivePaymentForm.ShowFor(this, _sourceRecord))
                        Close();
                };
                footer.Controls.Add(_receivePayment);
            }

            if (IsSale(_heading, _table))
            {
                _readyToInvoice = new Button
                {
                    Text = "Ready to Invoice",
                    Size = new Size(160, 34)
                };
                Theme.StyleGoldButton(_readyToInvoice);
                _readyToInvoice.Click += (_, _) => MarkSaleReadyToInvoice();
                footer.Controls.Add(_readyToInvoice);

                _invoiceSale = new Button
                {
                    Text = "Invoice",
                    Size = new Size(110, 34)
                };
                Theme.StyleGoldButton(_invoiceSale);
                _invoiceSale.Click += (_, _) => InvoiceSale();
                footer.Controls.Add(_invoiceSale);
                RefreshSaleInvoiceButtons();
            }

            footer.Resize += (_, _) =>
            {
                close.Location = new Point(Math.Max(20, footer.Width - 130), 13);
                int x = 20;
                if (_editSource != null)
                {
                    _editSource.Location = new Point(x, 13);
                    x = _editSource.Right + 12;
                }

                if (_readyToInvoice != null)
                {
                    _readyToInvoice.Location = new Point(x, 13);
                    x = _readyToInvoice.Right + 12;
                }

                if (_invoiceSale != null)
                {
                    _invoiceSale.Location = new Point(x, 13);
                    x = _invoiceSale.Right + 12;
                }

                if (_receivePayment != null)
                    _receivePayment.Location = new Point(x, 13);
            };
            return footer;
        }

        /// <summary>Footer label for the matching edit page, or null when this row has no editor.</summary>
        private string? EditCaption()
        {
            if (IsPurchase(_heading, _table))
                return "Edit purchase";
            if (IsSale(_heading, _table))
                return "Edit sales order";
            if (IsItem(_heading, _table))
                return "Edit item";
            if (IsInvoice(_heading, _table))
                return "Edit invoice";
            return null;
        }

        /// <summary>Table used for mutate checks on the Edit button.</summary>
        private string? EditTable()
        {
            if (IsPurchase(_heading, _table))
                return DataFiles.PurchaseSales;
            if (IsSale(_heading, _table))
                return DataFiles.Sales;
            if (IsItem(_heading, _table))
                return DataFiles.ItemCodes;
            if (IsInvoice(_heading, _table))
                return DataFiles.Invoices;
            return null;
        }

        /// <summary>
        /// Fill Create Invoice from this sales order (same as right-click Add to Invoice), then close details.
        /// </summary>
        private void InvoiceSale()
        {
            if (!DataFiles.SaleCanInvoice(_sourceRecord))
                return;

            Sales.AddSaleRecordToInvoice(
                _sourceRecord,
                this,
                stayOnPage: false,
                onSuccess: Close);
        }

        /// <summary>Set Status to Ready to Invoice on every line of this sales order.</summary>
        private void MarkSaleReadyToInvoice()
        {
            if (!DataAccess.CanMutate(DataFiles.Sales) ||
                !DataFiles.SaleCanMarkReadyToInvoice(_sourceRecord))
                return;

            var result = DataFiles.SetSalesOrderStatus(_sourceRecord, DataFiles.SaleStatusReadyToInvoice);
            if (!result.Ok)
            {
                ToastAlert.Error(this, result.Message);
                return;
            }

            _sourceRecord["Status"] = DataFiles.SaleStatusReadyToInvoice;
            if (_saleStatusValue != null)
                _saleStatusValue.Text = DataFiles.SaleStatusReadyToInvoice;
            RefreshSaleInvoiceButtons();
            ToastAlert.Success(
                this,
                result.Queued ? result.Message : "Status is Ready to Invoice.");
        }

        /// <summary>Grey Ready to Invoice after it is set, Invoice until ready and uninvoiced, and Edit when Closed.</summary>
        private void RefreshSaleInvoiceButtons()
        {
            if (_readyToInvoice != null)
                _readyToInvoice.Enabled = DataAccess.CanMutate(DataFiles.Sales) &&
                    DataFiles.SaleCanMarkReadyToInvoice(_sourceRecord);
            if (_invoiceSale != null)
                _invoiceSale.Enabled = DataFiles.SaleCanInvoice(_sourceRecord);
            if (_editSource != null && IsSale(_heading, _table))
                _editSource.Enabled = DataAccess.CanMutate(DataFiles.Sales) &&
                    DataFiles.SaleCanEdit(_sourceRecord);
        }

        /// <summary>Open the matching edit page and close this details window.</summary>
        private void EditSource()
        {
            if (IsSale(_heading, _table) && !DataFiles.SaleCanEdit(_sourceRecord))
                return;

            string? table = EditTable();
            if (table != null && !DataAccess.CanMutate(table))
            {
                LaunchEdit();
                return;
            }

            LaunchEdit();
            Close();
        }

        /// <summary>Hand this row to New Purchase, Create Sales Order, New Item, or Create Invoice.</summary>
        private void LaunchEdit()
        {
            if (IsPurchase(_heading, _table))
                global::CastRightCatchInvManagement.AddPurchase.OpenEdit(_sourceRecord);
            else if (IsSale(_heading, _table))
                SalesOrder.OpenEdit(_sourceRecord);
            else if (IsItem(_heading, _table))
                AddItemCode.OpenEdit(_sourceRecord);
            else if (IsInvoice(_heading, _table))
                InvoicePdf.OpenEdit(_sourceRecord);
        }

        /// <summary>Purchase Description is labeled Species so it matches the inventory wording.</summary>
        private static string DisplayCaption(string title, string key)
        {
            // Purchase Description is the species name; relabel so it matches inventory wording.
            if (title.Equals("Purchase", StringComparison.OrdinalIgnoreCase) &&
                key.Equals("Description", StringComparison.OrdinalIgnoreCase))
                return "Species";
            if (title.Equals("Purchase", StringComparison.OrdinalIgnoreCase) &&
                key.Equals("Location", StringComparison.OrdinalIgnoreCase))
                return "Warehouse";
            return key;
        }

        /// <summary>Banking Category dropdown; picking a name writes it onto the line.</summary>
        private Panel CategoryComboCell(string current)
        {
            var cell = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(12, 6, 12, 6),
                Height = 44
            };
            var label = new Label
            {
                Text = BankFeed.CategoryColumn.ToUpperInvariant(),
                Dock = DockStyle.Top,
                Height = 16
            };
            Theme.StyleFieldLabel(label);
            var box = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            Theme.StyleCombo(box);
            bool canEdit = DataAccess.CanMutate(DataFiles.BankTransactions);
            box.Enabled = canEdit;
            BankCategories.FillCombo(box, current);
            if (canEdit)
            {
                box.SelectedIndexChanged += (_, _) =>
                {
                    string pick = box.SelectedItem as string ?? BankCategories.Uncategorized;
                    var result = DataFiles.SetBankCategory(_sourceRecord, pick);
                    if (!result.Ok)
                    {
                        ToastAlert.Error(this, result.Message);
                        return;
                    }

                    _sourceRecord[BankFeed.CategoryColumn] = BankCategories.Display(pick);
                };
            }

            cell.Controls.Add(box);
            cell.Controls.Add(label);
            return cell;
        }

        /// <summary>One caption-plus-value cell; blank values show an em dash.</summary>
        private Panel FieldCell(string caption, string value, bool compact = false, string? fieldKey = null)
        {
            var cell = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = compact ? new Padding(8, 2, 8, 2) : new Padding(12, 6, 12, 6),
                Height = compact ? 36 : 44
            };
            var label = new Label
            {
                Text = caption.ToUpperInvariant(),
                Dock = DockStyle.Top,
                Height = compact ? 14 : 16
            };
            Theme.StyleFieldLabel(label);
            var box = new Label
            {
                Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
                Dock = DockStyle.Fill,
                Font = Theme.Body,
                ForeColor = Theme.Ink
            };
            // Sales-order Status is updated in place after Ready to Invoice.
            if (IsSale(_heading, _table) &&
                (fieldKey ?? caption).Equals("Status", StringComparison.OrdinalIgnoreCase))
                _saleStatusValue = box;
            cell.Controls.Add(box);
            cell.Controls.Add(label);
            return cell;
        }

        /// <summary>True for long text fields that should span every column.</summary>
        private static bool IsWide(string name)
        {
            return name.Equals("Notes", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Address", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Description", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Sold To", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("Ship To", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals(DataFiles.InvoiceLinesColumn, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Status first, then preferred customer/vendor keys, then remaining record fields.</summary>
        private static List<KeyValuePair<string, string>> OrderedFields(
            string title,
            Dictionary<string, string> record)
        {
            string[] prefer = title.Equals("Customer", StringComparison.OrdinalIgnoreCase)
                ? new[]
                {
                    DataFiles.RecordStatus, "Code", "Name", "Company", "Phone", "Email", "Contact Name",
                    "Terms", "Credit Limit", "Current Balance", "Established",
                    "Address", DataFiles.RoutingNumber, DataFiles.AccountNumber, "Description", "Notes"
                }
                : title.Equals("Vendor", StringComparison.OrdinalIgnoreCase)
                ? new[]
                {
                    DataFiles.RecordStatus, "Code", "Name", "Company", "Phone", "Contact Name", "Type", "Terms",
                    "Current Balance", "Finalized",
                    DataFiles.RoutingNumber, DataFiles.AccountNumber, "Description", "Notes"
                }
                : title.Equals("Invoice", StringComparison.OrdinalIgnoreCase) ||
                  title.Equals("Invoices", StringComparison.OrdinalIgnoreCase)
                ? new[]
                {
                    DataFiles.RecordStatus, "Invoice #", "Type", "Status", "Customer", "Vendor",
                    "Amount", "Paid", "Outstanding", "SO #", "PO #", "Due Date",
                    "Payment Date", "Payment Method", "Invoice Date"
                }
                : title.Equals("Banking", StringComparison.OrdinalIgnoreCase)
                ? new[]
                {
                    DataFiles.RecordStatus, "Date", "Amount", BankFeed.MatchStatusColumn, BankFeed.CategoryColumn,
                    "Account", "Description", "Invoice #", "SO #", "Customer Code", "Vendor Code",
                    "Method", "Reference", "Type", "Notes"
                }
                : Array.Empty<string>();

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<KeyValuePair<string, string>>();
            // Show status whenever the row has it, or when this is a customer/vendor card.
            if (TryGet(record, DataFiles.RecordStatus, out _) || prefer.Length > 0)
            {
                used.Add(DataFiles.RecordStatus);
                list.Add(new KeyValuePair<string, string>(
                    DataFiles.RecordStatus,
                    DataFiles.StatusOf(record)));
            }

            bool vendorCard = title.Equals("Vendor", StringComparison.OrdinalIgnoreCase);
            bool customerCard = title.Equals("Customer", StringComparison.OrdinalIgnoreCase);
            bool partyCard = vendorCard || customerCard;
            bool invoiceCard = title.Equals("Invoice", StringComparison.OrdinalIgnoreCase) ||
                               title.Equals("Invoices", StringComparison.OrdinalIgnoreCase);
            foreach (var key in prefer)
            {
                // Preferred keys that are missing or already listed are skipped.
                if (used.Contains(key))
                    continue;
                // Party Current Balance is computed (lots+bank or open invoices), even when the stored cell is blank.
                if (partyCard && key.Equals("Current Balance", StringComparison.OrdinalIgnoreCase))
                {
                    used.Add(key);
                    decimal owed = vendorCard
                        ? DataFiles.VendorCurrentBalance(record)
                        : DataFiles.CustomerCurrentBalance(record);
                    list.Add(new KeyValuePair<string, string>(
                        key,
                        MoneyFormat.Display(owed)));
                    continue;
                }

                // Older customer files stored the credit amount in Amount.
                if (title.Equals("Customer", StringComparison.OrdinalIgnoreCase) &&
                    key.Equals("Credit Limit", StringComparison.OrdinalIgnoreCase))
                {
                    TryGet(record, "Credit Limit", out var credit);
                    if (string.IsNullOrWhiteSpace(credit))
                        TryGet(record, "Amount", out credit);
                    used.Add(key);
                    used.Add("Amount");
                    list.Add(new KeyValuePair<string, string>(
                        key,
                        DisplayField(key, credit ?? "")));
                    continue;
                }

                if (!TryGet(record, key, out var value))
                    continue;
                used.Add(key);
                list.Add(new KeyValuePair<string, string>(
                    partyCard ? DataFiles.DisplayPartyColumn(key) : key,
                    DisplayField(key, value)));
            }

            // Older bank rows omit Category; still show Not categorized so the dropdown is present.
            if (title.Equals("Banking", StringComparison.OrdinalIgnoreCase) &&
                used.Add(BankFeed.CategoryColumn))
            {
                TryGet(record, BankFeed.CategoryColumn, out var category);
                list.Add(new KeyValuePair<string, string>(
                    BankFeed.CategoryColumn,
                    BankCategories.Display(category)));
            }

            foreach (var pair in record)
            {
                string key = pair.Key.Trim();
                // Skip unnamed or already-listed keys so the card does not repeat columns.
                if (key.Length == 0 || !used.Add(key))
                    continue;
                // Amount on a party card is Credit Limit (customer) or Current Balance (vendor).
                if (partyCard && key.Equals("Amount", StringComparison.OrdinalIgnoreCase))
                    continue;
                // Split leftover JSON is not a field to edit on a statement card.
                if (key.Equals(BankFeed.AllocationsColumn, StringComparison.OrdinalIgnoreCase))
                    continue;
                // Party bank-account names are edited on New Customer / New Vendor, not as raw JSON.
                if (key.Equals(DataFiles.BankAccountsColumn, StringComparison.OrdinalIgnoreCase))
                    continue;
                // Other extras are shown as the formatted Other list on the order header.
                if (key.Equals(DataFiles.OtherChargesColumn, StringComparison.OrdinalIgnoreCase))
                    continue;
                // Invoice details show the prefer list plus statements; skip the JSON blob and extra columns.
                if (invoiceCard)
                    continue;
                string shown = pair.Value ?? "";
                if (key.Equals(BankFeed.CategoryColumn, StringComparison.OrdinalIgnoreCase))
                    shown = BankCategories.Display(shown);
                if (key.Equals(BankFeed.MatchStatusColumn, StringComparison.OrdinalIgnoreCase))
                    shown = BankFeed.MatchStatus(record);
                list.Add(new KeyValuePair<string, string>(
                    partyCard ? DataFiles.DisplayPartyColumn(key) : key,
                    DisplayField(key, shown)));
            }

            return list;
        }

        /// <summary>Mask bank account numbers; other fields pass through.</summary>
        private static string DisplayField(string key, string value)
        {
            // Bank account numbers should not appear in full on a details card.
            if (key.Equals(DataFiles.AccountNumber, StringComparison.OrdinalIgnoreCase))
                return DataFiles.MaskAccountNumber(value);
            if (key.Equals(BankFeed.CategoryColumn, StringComparison.OrdinalIgnoreCase))
                return BankCategories.Display(value);
            return value ?? "";
        }

        /// <summary>Case-insensitive lookup of one record field.</summary>
        private static bool TryGet(Dictionary<string, string> record, string key, out string value)
        {
            foreach (var pair in record)
            {
                // Record keys are compared case-insensitively so "PO #" and "po #" both hit.
                if (pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    value = pair.Value ?? "";
                    return true;
                }
            }

            value = "";
            return false;
        }

        /// <summary>First non-blank field among the given keys, used for the window title.</summary>
        private static string First(Dictionary<string, string> record, params string[] keys)
        {
            foreach (var key in keys)
            {
                string value = DataFiles.GetRecord(record, key).Trim();
                // Title uses the first identity field that is actually filled.
                if (value.Length > 0)
                    return value;
            }

            return "";
        }

        /// <summary>True when this details popup is a purchases-table row.</summary>
        private static bool IsPurchase(string title, string? table) =>
            (table != null && table.Equals(DataFiles.PurchaseSales, StringComparison.OrdinalIgnoreCase)) ||
            title.Equals("Purchases", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("Purchase", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when this details popup is a sales-table row.</summary>
        private static bool IsSale(string title, string? table) =>
            (table != null && table.Equals(DataFiles.Sales, StringComparison.OrdinalIgnoreCase)) ||
            title.Equals("Sales", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("Sale", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when this details popup is a bank_transactions row.</summary>
        private static bool IsBanking(string title, string? table) =>
            (table != null && table.Equals(DataFiles.BankTransactions, StringComparison.OrdinalIgnoreCase)) ||
            title.Equals("Banking", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when this details popup is an invoices-table row.</summary>
        private static bool IsInvoice(string title, string? table) =>
            (table != null && table.Equals(DataFiles.Invoices, StringComparison.OrdinalIgnoreCase)) ||
            title.Equals("Invoices", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("Invoice", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when this details popup should open customer history instead of a field list.</summary>
        private static bool IsCustomer(string title, string? table) =>
            (table != null && table.Equals(DataFiles.Customers, StringComparison.OrdinalIgnoreCase)) ||
            title.Equals("Customers", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("Customer", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when this details popup should open vendor history instead of a field list.</summary>
        private static bool IsVendor(string title, string? table) =>
            (table != null && table.Equals(DataFiles.Vendors, StringComparison.OrdinalIgnoreCase)) ||
            title.Equals("Vendors", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("Vendor", StringComparison.OrdinalIgnoreCase);

        /// <summary>Inventory / item-code grids use the lots table instead of the field list.</summary>
        private static bool IsItem(string title, string? table) =>
            (table != null && table.Equals(DataFiles.ItemCodes, StringComparison.OrdinalIgnoreCase)) ||
            title.Equals("Inventory", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("Item Codes", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("Item", StringComparison.OrdinalIgnoreCase);
    }
}
