namespace CastRightCatchInvManagement
{
    /// <summary>Named bank accounts on a customer or vendor. Empty rows are not saved.</summary>
    internal sealed class PartyBankAccountEditor : Panel
    {
        private readonly List<Row> _rows = new();
        private readonly Button _add;

        /// <summary>Fires after a row is added, removed, or the control is resized.</summary>
        public event EventHandler? Changed;

        /// <summary>Build one blank account row and an add button.</summary>
        public PartyBankAccountEditor()
        {
            BackColor = Theme.Cream;
            _add = new Button
            {
                Text = "Add account",
                Size = new Size(140, 28)
            };
            Theme.StyleOutlineButton(_add);
            _add.Click += (_, _) =>
            {
                AddRow("");
                Relayout();
            };
            Controls.Add(_add);
            AddRow("");
            Relayout();
        }

        /// <summary>Replace the rows. Always leaves one blank row so they can type immediately.</summary>
        public void Set(IEnumerable<string> names)
        {
            foreach (var row in _rows.ToArray())
                RemoveRow(row, relayout: false);
            foreach (var name in names)
            {
                string text = (name ?? "").Trim();
                if (text.Length == 0)
                    continue;
                AddRow(text);
            }

            if (_rows.Count == 0)
                AddRow("");
            Relayout();
        }

        /// <summary>Account names with text. Blank rows are skipped.</summary>
        public List<string> Collect()
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in _rows)
            {
                string name = row.Name.Text.Trim();
                if (name.Length == 0 || !seen.Add(name))
                    continue;
                list.Add(name);
            }

            return list;
        }

        /// <summary>Stretch row widths when the parent card is resized.</summary>
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Relayout();
        }

        /// <summary>One name + remove row at the bottom of the list.</summary>
        private void AddRow(string name)
        {
            var row = new Row();
            row.Name.Text = name;
            row.Remove.Click += (_, _) => RemoveRow(row, relayout: true);
            _rows.Add(row);
            Controls.Add(row.Host);
        }

        /// <summary>Drop a row. Keep one blank row so the list is never empty.</summary>
        private void RemoveRow(Row row, bool relayout)
        {
            _rows.Remove(row);
            Controls.Remove(row.Host);
            row.Host.Dispose();
            if (_rows.Count == 0)
                AddRow("");
            if (relayout)
                Relayout();
        }

        /// <summary>Stack rows then the add button and grow this panel to fit.</summary>
        private void Relayout()
        {
            const int rowH = 34;
            int width = Math.Max(240, Width);
            int y = 0;
            foreach (var row in _rows)
            {
                row.Host.SetBounds(0, y, width, rowH);
                row.LayoutFields(width);
                y += rowH + 8;
            }

            _add.Location = new Point(0, y);
            Height = _add.Bottom;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>One account line: name and remove.</summary>
        private sealed class Row
        {
            public Panel Host { get; } = new() { BackColor = Theme.Cream };
            public TextBox Name { get; }
            public Button Remove { get; }

            public Row()
            {
                Name = new TextBox { PlaceholderText = "Account name" };
                Remove = new Button { Text = "Remove", Size = new Size(80, 26) };
                Theme.StyleField(Name);
                Theme.StyleOutlineButton(Remove);
                Host.Controls.Add(Name);
                Host.Controls.Add(Remove);
            }

            /// <summary>Name fills the row; remove stays on the right.</summary>
            public void LayoutFields(int width)
            {
                Remove.Location = new Point(Math.Max(240, width - 80), 4);
                Name.SetBounds(0, 4, Math.Max(80, Remove.Left - 8), 26);
            }
        }
    }
}
