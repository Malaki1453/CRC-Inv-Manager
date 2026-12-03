namespace CastRightCatchInvManagement
{
    /// <summary>Named Other extras on a sales order or purchase: what it is, price, per pound or flat.</summary>
    internal sealed class OtherChargesEditor : Panel
    {
        private const int NameWidth = 140;
        private const int PriceWidth = 88;
        private const int KindWidth = 118;
        private const int Gap = 8;
        private const int BoxHeight = 26;
        private const int ButtonSize = 26;
        private const int RowPitch = 32;
        private readonly List<Row> _rows = new();
        private readonly Label _caption;
        private readonly Button _add;
        private readonly Button _remove;

        /// <summary>Fires after a row is added, removed, typed, or the kind changes.</summary>
        public event EventHandler? Changed;

        /// <summary>Build the OTHER caption, one blank extra, and + − squares.</summary>
        public OtherChargesEditor()
        {
            BackColor = Theme.Paper;
            Width = NameWidth + Gap + PriceWidth + Gap + KindWidth;
            _caption = new Label
            {
                Text = "OTHER",
                Location = new Point(0, 0),
                AutoSize = true
            };
            Theme.StyleFieldLabel(_caption);
            _add = SquareButton("+");
            _remove = SquareButton("−");
            _add.Click += (_, _) =>
            {
                AddRow("", "", DataFiles.OtherChargePerPound);
                Relayout();
            };
            _remove.Click += (_, _) => RemoveLast();
            Controls.Add(_caption);
            Controls.Add(_add);
            Controls.Add(_remove);
            AddRow("", "", DataFiles.OtherChargePerPound);
            Relayout();
        }

        /// <summary>Replace the rows. Empty input leaves one blank row to type into.</summary>
        public void Set(IEnumerable<DataFiles.OtherCharge> charges)
        {
            foreach (var row in _rows.ToArray())
                RemoveRow(row, relayout: false);
            foreach (var item in charges)
                AddRow(item.Name, item.Amount, item.Kind);

            if (_rows.Count == 0)
                AddRow("", "", DataFiles.OtherChargePerPound);
            Relayout();
        }

        /// <summary>Named extras with a non-zero price. Blank rows are skipped.</summary>
        public List<DataFiles.OtherCharge> Collect()
        {
            var list = new List<DataFiles.OtherCharge>();
            foreach (var row in _rows)
            {
                if (!MoneyFormat.TryParse(row.Price.Text, out decimal amount) || amount == 0)
                    continue;
                list.Add(new DataFiles.OtherCharge(
                    row.Name.Text.Trim(),
                    MoneyFormat.Store(amount),
                    DataFiles.NormalizeOtherChargeKind(row.Kind.Text)));
            }

            return list;
        }

        /// <summary>Sum of per-pound extras for every product line.</summary>
        public decimal PerPoundTotal() => DataFiles.OtherChargesPerPound(Collect());

        /// <summary>Sum of flat extras added once to the order total.</summary>
        public decimal FlatTotal() => DataFiles.OtherChargesFlat(Collect());

        /// <summary>One name + price + rate row at the bottom of the list.</summary>
        private void AddRow(string name, string amount, string kind)
        {
            var row = new Row();
            row.Name.Text = name;
            row.Price.Text = string.IsNullOrWhiteSpace(amount) ? "" : MoneyFormat.Display(amount);
            SelectKind(row.Kind, kind);
            row.Name.TextChanged += (_, _) => Notify();
            row.Price.TextChanged += (_, _) => Notify();
            row.Kind.SelectedIndexChanged += (_, _) => Notify();
            _rows.Add(row);
            Controls.Add(row.Host);
        }

        /// <summary>Drop the last extra. Keep one blank row so the list is never empty.</summary>
        private void RemoveLast()
        {
            if (_rows.Count == 0)
                return;
            if (_rows.Count == 1)
            {
                var only = _rows[0];
                only.Name.Text = "";
                only.Price.Text = "";
                SelectKind(only.Kind, DataFiles.OtherChargePerPound);
                Relayout();
                return;
            }

            RemoveRow(_rows[^1], relayout: true);
        }

        /// <summary>Drop a row. Keep one blank row so the list is never empty.</summary>
        private void RemoveRow(Row row, bool relayout)
        {
            _rows.Remove(row);
            Controls.Remove(row.Host);
            row.Host.Dispose();
            if (_rows.Count == 0)
                AddRow("", "", DataFiles.OtherChargePerPound);
            if (relayout)
                Relayout();
        }

        /// <summary>Stack extras under OTHER, then the + − squares, and grow to fit.</summary>
        private void Relayout()
        {
            int y = 16;
            int width = NameWidth + Gap + PriceWidth + Gap + KindWidth;
            foreach (var row in _rows)
            {
                row.Host.SetBounds(0, y, width, BoxHeight);
                row.LayoutFields();
                y += RowPitch;
            }

            _add.Location = new Point(0, y);
            _remove.Location = new Point(ButtonSize + 6, y);
            Size = new Size(width, _add.Bottom);
            Notify();
        }

        /// <summary>Enable − when there is a row to drop or clear, then tell the header to recalc.</summary>
        private void Notify()
        {
            _remove.Enabled = _rows.Count > 1 ||
                (_rows.Count == 1 && HasTypedValue(_rows[0]));
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private static bool HasTypedValue(Row row) =>
            row.Name.Text.Trim().Length > 0 ||
            (MoneyFormat.TryParse(row.Price.Text, out decimal amount) && amount != 0);

        private static void SelectKind(ComboBox box, string kind)
        {
            string normalized = DataFiles.NormalizeOtherChargeKind(kind);
            int index = box.FindStringExact(normalized);
            box.SelectedIndex = index >= 0 ? index : 0;
        }

        /// <summary>Navy outline square used for + and −.</summary>
        private static Button SquareButton(string text)
        {
            var button = new Button
            {
                Text = text,
                Size = new Size(ButtonSize, ButtonSize),
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = Padding.Empty,
                Margin = Padding.Empty,
                TabStop = false
            };
            Theme.StyleOutlineButton(button);
            return button;
        }

        /// <summary>One Other line: what it is, price, per pound or flat.</summary>
        private sealed class Row
        {
            public Panel Host { get; } = new() { BackColor = Theme.Paper };
            public TextBox Name { get; }
            public TextBox Price { get; }
            public ComboBox Kind { get; }

            public Row()
            {
                Name = new TextBox { PlaceholderText = " What it is" };
                Price = new TextBox
                {
                    PlaceholderText = "Price ",
                    TextAlign = HorizontalAlignment.Right
                };
                Kind = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    IntegralHeight = false
                };
                Kind.Items.Add(DataFiles.OtherChargePerPound);
                Kind.Items.Add(DataFiles.OtherChargeFlat);
                Kind.SelectedIndex = 0;
                Theme.StyleField(Name);
                Theme.StyleField(Price);
                MoneyFormat.BindInput(Price);
                Theme.StyleCombo(Kind);
                Host.Controls.Add(Name);
                Host.Controls.Add(Price);
                Host.Controls.Add(Kind);
            }

            /// <summary>Three warehouse-sized boxes in a row: name, price, rate.</summary>
            public void LayoutFields()
            {
                Name.SetBounds(0, 0, NameWidth, BoxHeight);
                Price.SetBounds(NameWidth + Gap, 0, PriceWidth, BoxHeight);
                Kind.SetBounds(NameWidth + Gap + PriceWidth + Gap, 0, KindWidth, BoxHeight);
            }
        }
    }
}
