using System.Drawing.Drawing2D;
using System.Globalization;

namespace CastRightCatchInvManagement
{
    /// <summary>One editable invoice line (PO, product, lot, cases, volume, price).</summary>
    internal sealed class InvoiceLineRow : Panel
    {
        public const int RowHeight = 42;

        private readonly TextBox _po;
        private readonly TextBox _product;
        private readonly TextBox _lot;
        private readonly TextBox _ordered;
        private readonly TextBox _shipped;
        private readonly TextBox _description;
        private readonly TextBox _weight;
        private readonly TextBox _price;
        private readonly Label _amount;
        private readonly Button _remove;
        private string _coo = "";
        private string _packSize = "";
        private bool _locked;
        private bool _filling;

        public event EventHandler? Changed;
        public event EventHandler? RemoveRequested;
        public event EventHandler<string>? PoRequested;

        /// <summary>Build the invoice-line editors and wire PO fill plus amount recalculation.</summary>
        public InvoiceLineRow()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);
            Height = RowHeight;
            MinimumSize = new Size(120, RowHeight);
            BackColor = Theme.Paper;
            Cursor = Cursors.Default;
            Theme.EnableDoubleBuffer(this);

            _po = MakeBox();
            _product = MakeBox();
            _lot = MakeBox();
            _ordered = MakeQtyBox();
            _shipped = MakeQtyBox();
            _description = MakeBox();
            _weight = MakeQtyBox();
            _price = MakeQtyBox();
            MoneyFormat.BindInput(_price);
            _amount = new Label
            {
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                Font = Theme.Body,
                ForeColor = Theme.Ink,
                BackColor = Theme.GridAlt,
                Padding = new Padding(4, 0, 8, 0)
            };

            _remove = new Button
            {
                Text = "–",
                TextAlign = ContentAlignment.MiddleCenter,
                TabStop = false
            };
            Theme.StyleOutlineButton(_remove);
            _remove.FlatAppearance.BorderSize = 0;
            _remove.Font = Theme.BodyBold;
            _remove.Click += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);

            Controls.Add(_po);
            Controls.Add(_product);
            Controls.Add(_lot);
            Controls.Add(_ordered);
            Controls.Add(_shipped);
            Controls.Add(_description);
            Controls.Add(_weight);
            Controls.Add(_price);
            Controls.Add(_amount);
            Controls.Add(_remove);

            _po.Leave += (_, _) => RequestPoFill();
            _po.KeyDown += (_, e) =>
            {
                // Enter on PO # should fill the line, not beep.
                if (e.KeyCode != Keys.Enter)
                    return;
                e.SuppressKeyPress = true;
                RequestPoFill();
            };

            foreach (var box in Fields())
                box.TextChanged += (_, _) => OnFieldChanged();

            Resize += (_, _) => LayoutFields();
            LayoutFields();
        }

        public bool Locked => _locked;

        /// <summary>Limit PO autocomplete to unused POs for the current customer or vendor.</summary>
        public void SetPoSuggestions(AutoCompleteStringCollection source)
        {
            _po.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            _po.AutoCompleteSource = AutoCompleteSource.CustomSource;
            _po.AutoCompleteCustomSource = source;
        }

        /// <summary>Freeze a filled line so later PO lookups cannot overwrite it.</summary>
        public void Lock()
        {
            // Lock is idempotent; already-frozen rows stay painted as text.
            if (_locked)
                return;

            _locked = true;
            foreach (var box in Fields())
            {
                box.Visible = false;
                box.Enabled = false;
                box.TabStop = false;
                box.ReadOnly = true;
            }

            _amount.Visible = false;
            BackColor = Theme.GridAlt;
            Cursor = Cursors.Default;
            TabStop = false;
            Refresh();
        }

        /// <summary>Put the caret on PO # unless this line is already locked.</summary>
        public void FocusPo()
        {
            // Locked rows hide the editors; focusing PO would do nothing useful.
            if (!_locked)
                _po.Focus();
        }

        /// <summary>Load this line from a sale or purchase row, then recalc amount.</summary>
        public void FillFromRecord(Dictionary<string, string> record)
        {
            // Locked lines are finished; empty records would wipe typed values.
            if (_locked || record.Count == 0)
                return;

            _filling = true;
            try
            {
                ApplyRecord(record);
            }
            finally
            {
                // Recalc once after all fields are set, not on each TextChanged.
                _filling = false;
            }

            RecalcAmount();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Snapshot the current editors, including computed amount.</summary>
        public InvoiceLine GetLine()
        {
            return new InvoiceLine
            {
                PoNumber = _po.Text.Trim(),
                ProductId = _product.Text.Trim(),
                LotNumber = _lot.Text.Trim(),
                Ordered = _ordered.Text.Trim(),
                Shipped = _shipped.Text.Trim(),
                Description = _description.Text.Trim(),
                Coo = _coo,
                PackSize = _packSize,
                Weight = _weight.Text.Trim(),
                Price = MoneyFormat.Store(_price.Text),
                Amount = ComputedAmount()
            };
        }

        /// <summary>Load this line from a draft invoice line.</summary>
        public void FillFromLine(InvoiceLine line)
        {
            _filling = true;
            try
            {
                _po.Text = line.PoNumber ?? "";
                _product.Text = line.ProductId ?? "";
                _lot.Text = line.LotNumber ?? "";
                _ordered.Text = line.Ordered ?? "";
                _shipped.Text = line.Shipped ?? "";
                _description.Text = line.Description ?? "";
                _coo = line.Coo ?? "";
                _packSize = line.PackSize ?? "";
                _weight.Text = line.Weight ?? "";
                _price.Text = MoneyFormat.Display(line.Price);
            }
            finally
            {
                _filling = false;
            }

            RecalcAmount();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>True when any editor on this line has text.</summary>
        public bool HasContent()
        {
            return Fields().Any(box => !string.IsNullOrWhiteSpace(box.Text));
        }

        /// <summary>On a locked row, send clicks to Remove instead of hidden editors.</summary>
        protected override void OnMouseDown(MouseEventArgs e)
        {
            // Editors are hidden after Lock; focus Remove so Delete still works.
            if (_locked)
            {
                _remove.Focus();
                return;
            }

            base.OnMouseDown(e);
        }

        /// <summary>Draw the row border, gold accent, and locked-cell text when editors are hidden.</summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.None;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.None;
            using var border = new Pen(_locked ? Theme.GridLine : Theme.CreamDark, 1);
            e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            using var gold = new SolidBrush(_locked ? Theme.GoldLight : Theme.Gold);
            e.Graphics.FillRectangle(gold, 0, 0, 3, Height);

            // Unlocked rows paint through the live text boxes.
            if (!_locked)
                return;

            var slots = InvoiceLineLayout.Slots(Width);
            DrawLocked(e.Graphics, _po.Text, slots.Po);
            DrawLocked(e.Graphics, _product.Text, slots.Product);
            DrawLocked(e.Graphics, _lot.Text, slots.Lot);
            DrawLocked(e.Graphics, _ordered.Text, slots.Ordered, right: true);
            DrawLocked(e.Graphics, _shipped.Text, slots.Shipped, right: true);
            DrawLocked(e.Graphics, _description.Text, slots.Description);
            DrawLocked(e.Graphics, _weight.Text, slots.Weight, right: true);
            DrawLocked(e.Graphics, MoneyFormat.Display(_price.Text), slots.Price, right: true);
            DrawLocked(e.Graphics, _amount.Text, slots.Amount, right: true);
        }

        /// <summary>Paint one frozen cell so locked lines still show their values.</summary>
        private static void DrawLocked(Graphics g, string text, Rectangle slot, bool right = false)
        {
            var align = right ? TextFormatFlags.Right : TextFormatFlags.Left;
            TextRenderer.DrawText(
                g,
                text,
                Theme.Body,
                slot,
                Theme.Ink,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        /// <summary>Ask the parent form to fill this PO when the user leaves the PO box.</summary>
        private void RequestPoFill()
        {
            // Locked/filling writes should not trigger another lookup.
            if (_locked || _filling)
                return;

            string po = _po.Text.Trim();
            // An empty PO box is not a lookup request.
            if (po.Length == 0)
                return;

            PoRequested?.Invoke(this, po);
        }

        /// <summary>Copy sale/purchase fields onto this line, keeping blank cells when the source is empty.</summary>
        private void ApplyRecord(Dictionary<string, string> record)
        {
            string item = DataFiles.GetRecord(record, "Item Code");
            string description = DataFiles.GetRecord(record, "Description");
            string pack = DataFiles.GetRecord(record, "Pack Size");
            string coo = DataFiles.GetRecord(record, "COO");
            string cs = DataFiles.GetRecord(record, "CS");
            string volume = DataFiles.GetRecord(record, "Volume");
            string po = DataFiles.SalePo(record);
            // Purchases store PO # directly; sales use the customer-PO helper first.
            if (po.Length == 0)
                po = DataFiles.GetRecord(record, "PO #").Trim();
            string lot = DataFiles.SaleLot(record);

            // Keep a typed PO when the source row has none.
            if (po.Length > 0)
                _po.Text = po;
            // Item code is the product id on the invoice line.
            if (item.Length > 0)
                _product.Text = item;
            // Lot is the purchase lot (sales PO #), not the customer PO.
            if (lot.Length > 0)
                _lot.Text = lot;
            // Ordered and shipped start equal; the user can change shipped later.
            if (cs.Length > 0)
            {
                _ordered.Text = cs;
                _shipped.Text = cs;
            }

            var parts = new List<string>();
            // Description and pack stay in the description cell; COO prints on the PDF origin line.
            if (description.Length > 0)
                parts.Add(description);
            if (pack.Length > 0)
                parts.Add(pack);
            if (parts.Count > 0)
                _description.Text = string.Join("  ·  ", parts);
            if (coo.Length > 0)
                _coo = coo;

            // Volume on the sale/purchase becomes invoice weight.
            if (volume.Length > 0)
                _weight.Text = volume;

            string sell = DataFiles.GetRecordAny(
                record,
                "Sell Price / LB",
                "Price LB",
                "Price / LB Sold",
                "Price Paid / LB",
                "Total Cost / LB");
            // Prefer sell price; fall back to purchase cost when invoicing a PO.
            if (sell.Length > 0)
                _price.Text = MoneyFormat.Display(sell);
        }

        /// <summary>Recalc amount when the user edits a field, but not during programmatic fills.</summary>
        private void OnFieldChanged()
        {
            // Fill writes several boxes; wait until that batch finishes.
            if (_filling)
                return;
            RecalcAmount();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Amount is weight times price; skip the write when the text did not change.</summary>
        private void RecalcAmount()
        {
            string text = MoneyFormat.Compact(ComputedAmount());
            // Avoid a TextChanged loop when the formatted amount is already showing.
            if (_amount.Text == text)
                return;
            _filling = true;
            _amount.Text = text;
            _filling = false;
        }

        /// <summary>Exact line total used for save; the label may show 1.23m instead of every zero.</summary>
        private decimal ComputedAmount() =>
            ParseNumber(_weight.Text) * ParseNumber(_price.Text);

        /// <summary>Place editors in the shared invoice-line column slots.</summary>
        private void LayoutFields()
        {
            var slots = InvoiceLineLayout.Slots(Width);
            _po.Bounds = slots.Po;
            _product.Bounds = slots.Product;
            _lot.Bounds = slots.Lot;
            _ordered.Bounds = slots.Ordered;
            _shipped.Bounds = slots.Shipped;
            _description.Bounds = slots.Description;
            _weight.Bounds = slots.Weight;
            _price.Bounds = slots.Price;
            _amount.Bounds = slots.Amount;
            _remove.Bounds = slots.Remove;
        }

        /// <summary>Editable boxes that participate in HasContent and change events.</summary>
        private IEnumerable<TextBox> Fields()
        {
            yield return _po;
            yield return _product;
            yield return _lot;
            yield return _ordered;
            yield return _shipped;
            yield return _description;
            yield return _weight;
            yield return _price;
        }

        /// <summary>Borderless themed editor used by every invoice cell.</summary>
        private static TextBox MakeBox()
        {
            var box = new FlatTextBox();
            Theme.StyleField(box);
            box.BorderStyle = BorderStyle.None;
            box.Height = 26;
            return box;
        }

        /// <summary>Qty and money editor; right-aligned so cents stay visible in a tight column.</summary>
        private static TextBox MakeQtyBox()
        {
            var box = MakeBox();
            box.TextAlign = HorizontalAlignment.Right;
            return box;
        }

        /// <summary>Parse a money or quantity cell, treating blank or junk as zero.</summary>
        public static decimal ParseNumber(string? text)
        {
            // Blank cells are zero so totals can sum mixed empty/filled lines.
            if (string.IsNullOrWhiteSpace(text))
                return 0;

            string cleaned = text.Replace("$", "", StringComparison.OrdinalIgnoreCase)
                .Replace("LB", "", StringComparison.OrdinalIgnoreCase)
                .Replace("lbs", "", StringComparison.OrdinalIgnoreCase)
                .Trim();

            // Prefer the user's locale (typed values).
            if (decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.CurrentCulture, out var value))
                return value;
            // CSV/PDF numbers often use invariant format.
            if (decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out value))
                return value;
            // Unparseable text should not throw from a grid cell.
            return 0;
        }
    }

    /// <summary>Text box without the default 3D client edge, for invoice line cells.</summary>
    internal sealed class FlatTextBox : TextBox
    {
        /// <summary>Clear WS_EX_CLIENTEDGE and WS_BORDER so Theme.StyleField can draw the border.</summary>
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle &= ~0x00000200;
                cp.Style &= ~0x00800000;
                return cp;
            }
        }
    }

    /// <summary>Column rectangles for an invoice product line at a given width.</summary>
    internal static class InvoiceLineLayout
    {
        /// <summary>Compute editor bounds, giving leftover width to Description.</summary>
        public static InvoiceLineSlots Slots(int width)
        {
            int pad = 10;
            int y = 8;
            int h = 26;
            int gap = 6;
            int remove = 28;
            int inner = Math.Max(560, width - pad * 2 - remove - gap);
            int po = 130;
            int product = 72;
            int lot = 128;
            int qty = 52;
            int weight = 76;
            int price = 88;
            int amount = 118;
            int used = po + product + lot + qty + qty + weight + price + amount + gap * 7;
            int desc = Math.Max(80, inner - used);

            int x = pad;
            var poR = new Rectangle(x, y, po, h); x += po + gap;
            var productR = new Rectangle(x, y, product, h); x += product + gap;
            var lotR = new Rectangle(x, y, lot, h); x += lot + gap;
            var orderedR = new Rectangle(x, y, qty, h); x += qty + gap;
            var shippedR = new Rectangle(x, y, qty, h); x += qty + gap;
            var descR = new Rectangle(x, y, desc, h); x += desc + gap;
            var weightR = new Rectangle(x, y, weight, h); x += weight + gap;
            var priceR = new Rectangle(x, y, price, h); x += price + gap;
            var amountR = new Rectangle(x, y, amount, h); x += amount + gap;
            var removeR = new Rectangle(x, y, remove, h);
            return new InvoiceLineSlots(poR, productR, lotR, orderedR, shippedR, descR, weightR, priceR, amountR, removeR);
        }
    }

    /// <summary>Pixel bounds for each editor on an invoice line.</summary>
    internal readonly record struct InvoiceLineSlots(
        Rectangle Po,
        Rectangle Product,
        Rectangle Lot,
        Rectangle Ordered,
        Rectangle Shipped,
        Rectangle Description,
        Rectangle Weight,
        Rectangle Price,
        Rectangle Amount,
        Rectangle Remove);

    /// <summary>One invoice line as stored on the draft before PDF output.</summary>
    internal sealed class InvoiceLine
    {
        public string PoNumber { get; set; } = "";
        public string ProductId { get; set; } = "";
        public string LotNumber { get; set; } = "";
        public string Ordered { get; set; } = "";
        public string Shipped { get; set; } = "";
        public string Description { get; set; } = "";
        public string Coo { get; set; } = "";
        public string PackSize { get; set; } = "";
        public string Weight { get; set; } = "";
        public string Price { get; set; } = "";
        public decimal Amount { get; set; }
    }

    /// <summary>Full invoice payload used to build the PDF.</summary>
    internal sealed class InvoiceDraft
    {
        private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = false,
            PropertyNameCaseInsensitive = true
        };

        public string InvoiceNumber { get; set; } = "";
        public DateTime InvoiceDate { get; set; } = DateTime.Today;
        public string SoNumber { get; set; } = "";
        public string CustomerCode { get; set; } = "";
        public string CustomerName { get; set; } = "";
        public string Terms { get; set; } = "";
        public string ShipVia { get; set; } = "";
        public string SalesRep { get; set; } = "";
        public DateTime ShipDate { get; set; } = DateTime.Today;
        public bool Received { get; set; }
        public string PoNumber { get; set; } = "";
        public string VendorCode { get; set; } = "";
        public string VendorName { get; set; } = "";
        public string IssuerName { get; set; } = "";
        public string IssuerAddress { get; set; } = "";
        public string IssuerPhone { get; set; } = "";
        public string SoldTo { get; set; } = "";
        public string ShipTo { get; set; } = "";
        public decimal Discount { get; set; }
        public decimal Freight { get; set; }
        public string FreightCompany { get; set; } = "";
        public decimal TaxRate { get; set; }
        public bool TaxIsPercent { get; set; }
        public List<InvoiceLine> Lines { get; set; } = new();

        /// <summary>Serialize this draft for storage on the invoices row.</summary>
        public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this, JsonOptions);

        /// <summary>Restore a stored invoice snapshot, or null when the JSON is missing or invalid.</summary>
        public static InvoiceDraft? FromJson(string? json)
        {
            // Missing snapshots mean rebuild from sales/purchases instead.
            if (string.IsNullOrWhiteSpace(json))
                return null;
            try
            {
                return System.Text.Json.JsonSerializer.Deserialize<InvoiceDraft>(json, JsonOptions);
            }
            // Corrupt snapshots should not prevent rebuilding from sales/purchases.
            catch
            {
                return null;
            }
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public decimal TotalWeight => Lines.Sum(line => InvoiceLineRow.ParseNumber(line.Weight));
        [System.Text.Json.Serialization.JsonIgnore]
        public decimal SubTotal => Lines.Sum(line => line.Amount);
        [System.Text.Json.Serialization.JsonIgnore]
        public decimal Tax
        {
            get
            {
                // "#" mode stores a dollar amount in TaxRate; "%" computes from the taxable subtotal.
                if (!TaxIsPercent)
                    return TaxRate;

                decimal taxable = Math.Max(0m, SubTotal - Discount);
                return Math.Round(taxable * TaxRate / 100m, 2, MidpointRounding.AwayFromZero);
            }
        }
        [System.Text.Json.Serialization.JsonIgnore]
        public decimal InvoiceTotal => SubTotal - Discount + Freight + Tax;
    }
}
