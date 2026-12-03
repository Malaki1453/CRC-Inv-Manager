namespace CastRightCatchInvManagement
{
    /// <summary>
    /// Sales grid page. Each row is a sold product line from the sales table.
    /// Clicks on a data row:
    /// double-click → View Details,
    /// Shift+click or right-click Add to Invoice → fill Create Invoice (replaces a different sale already on it),
    /// middle-click → open the sales-order PDF if one exists, otherwise fill Create Sales Order.
    /// Right-click Edit Sale is wired by <see cref="UiStyle.BindRowEdit"/>.
    /// </summary>
    public partial class Sales : Form, INavigationPage
    {
        /// <summary>Wire the sales grid, New Sale, row edit, PDF, and invoice/sales-order shortcuts.</summary>
        public Sales()
        {
            InitializeComponent();
            UiStyle.ApplyDataPage(
                this,
                "Sales",
                lblTitle,
                btnUpload,
                dataGridView1,
                "New Sale",
                (_, _) => SalesOrder.OpenNew());
            UiStyle.BindRowEdit(
                dataGridView1,
                SalesOrder.OpenEdit,
                "Sale",
                "Edit Sale",
                ("Show PDF", ShowSalePdf),
                new UiStyle.RowAction(
                    "Add to Invoice",
                    record => AddSaleRecordToInvoice(
                        record,
                        this,
                        stayOnPage: Navigator.IsOpen(AppPage.InvoicePdf)),
                    DataFiles.SaleCanInvoice));
            DataFiles.DataChanged += LoadTable;
            dataGridView1.CellMouseClick += dataGridView1_CellMouseClick;
            dataGridView1.CellMouseDown += dataGridView1_CellMouseDown;
            LoadTable();
        }

        /// <summary>Called when this page is shown or the Current/Old view changes. Reloads the grid.</summary>
        public void HighlightCurrentPage() => LoadTable();

        /// <summary>Fill the grid from sales (live only, or archive + live when Old is on).</summary>
        private void LoadTable() => DataFiles.FillGrid(dataGridView1, DataFiles.Sales);

        /// <summary>Redraw the sales-order PDF from this SO so the current letterhead is stored, then open it.</summary>
        private void ShowSalePdf(Dictionary<string, string> record)
        {
            string so = DataFiles.GetRecord(record, "SO #").Trim();
            DataFiles.ShowPdf(
                DataFiles.PdfKindSalesOrder,
                so,
                "sales order " + so,
                () =>
                {
                    string? path = SalesOrderDocument.SaveFromSo(so);
                    // No matching sales-order lines, so there is nothing to draw.
                    if (path == null)
                    {
                        ToastAlert.Error(this, "Could not create a PDF for this sales order.");
                        return;
                    }

                    DataFiles.OpenPdf(path, DataFiles.PdfKindSalesOrder, so);
                },
                refresh: true);
        }

        /// <summary>
        /// Shift+left-click a sale: add that PO’s lines to Create Invoice but keep this page visible.
        /// Plain left-click does nothing extra (selection / edit still work as usual).
        /// </summary>
        private void dataGridView1_CellMouseClick(object? sender, DataGridViewCellMouseEventArgs e)
        {
            // Ignore header clicks and non-left buttons.
            if (e.Button != MouseButtons.Left || e.RowIndex < 0)
                return;
            // Plain left-click is selection only; Shift+click adds to the invoice.
            if ((ModifierKeys & Keys.Shift) != Keys.Shift)
                return;

            var record = DataFiles.GridRowToRecord(dataGridView1, e.RowIndex);
            // Not Ready to Invoice, or already invoiced: Shift+click must not start a second invoice.
            if (!DataFiles.SaleCanInvoice(record))
                return;

            AddSaleToDocument(e.RowIndex, invoice: true, stayOnPage: true);
        }

        /// <summary>
        /// Middle-click a sale: work with a sales order.
        /// If the row already has an SO # and a stored PDF, open that PDF.
        /// Otherwise fill Create Sales Order from this PO and go there.
        /// </summary>
        private void dataGridView1_CellMouseDown(object? sender, DataGridViewCellMouseEventArgs e)
        {
            // Middle-click is the sales-order shortcut; other buttons are handled elsewhere.
            if (e.Button != MouseButtons.Middle || e.RowIndex < 0)
                return;

            AddSaleToDocument(e.RowIndex, invoice: false);
        }

        /// <summary>
        /// Fill Create Invoice from this sale (every line on the customer PO / SO #).
        /// Same path as right-click Add to Invoice. <paramref name="onSuccess"/> runs after a successful add
        /// (sales-order details closes itself). <paramref name="stayOnPage"/> true keeps Sales visible
        /// (Shift+click, or Create Invoice already open).
        /// </summary>
        internal static void AddSaleRecordToInvoice(
            Dictionary<string, string> record,
            Control? toastHost,
            bool stayOnPage,
            Action? onSuccess = null)
        {
            // SalePo is Invoice # (customer PO). Grid PO # is the purchase lot, shown as "Lot #".
            string po = DataFiles.SalePo(record);
            string so = DataFiles.GetRecord(record, "SO #");
            // Prefill looks up sale lines by customer PO (Invoice #) or SO #, not the purchase lot.
            if (po.Length == 0 && so.Length == 0)
            {
                ShowAddResultOn(toastHost, "This sales order has no SO # or customer PO.");
                return;
            }

            // An issued invoice already exists for this SO: do not start a second one.
            if (DataFiles.SaleAlreadyInvoiced(record))
            {
                ShowAddResultOn(toastHost, "This sales order already has an invoice.");
                return;
            }

            // Status is still Open (or another non-ready value): Ready to Invoice is the step before billing.
            if (!DataFiles.SaleIsReadyToInvoice(record))
            {
                ShowAddResultOn(
                    toastHost,
                    "Mark this sales order Ready to Invoice before creating an invoice.");
                return;
            }

            var prefill = new InvoiceSalePrefill
            {
                Po = po,
                So = so,
                ItemCode = DataFiles.GetRecord(record, "Item Code"),
                CustomerCode = DataFiles.GetRecord(record, "Customer Code"),
                CustomerName = DataFiles.GetRecord(record, "Customer")
            };

            var form = Navigator.Ensure<InvoicePdf>(AppPage.InvoicePdf);
            form.TryAddSale(prefill, error =>
            {
                if (error != null)
                {
                    ShowAddResultOn(toastHost, error);
                    return;
                }

                onSuccess?.Invoke();
                // Shift+click / already-open Create Invoice: stay put. Otherwise open Create Invoice.
                if (stayOnPage)
                {
                    // Details already closed itself; skip a success toast on a disposed host.
                    if (onSuccess == null)
                        ShowAddResultOn(toastHost, null);
                    return;
                }

                Navigator.GoTo(AppPage.InvoicePdf);
            });
        }

        /// <summary>Add this grid row to Create Invoice or Create Sales Order, or open an existing SO PDF.</summary>
        private void AddSaleToDocument(int rowIndex, bool invoice, bool stayOnPage = false)
        {
            var record = DataFiles.GridRowToRecord(dataGridView1, rowIndex);
            // SalePo is Invoice # (customer PO). Stored PO # is the purchase lot (display "Lot #").
            string po = DataFiles.SalePo(record);
            string so = DataFiles.GetRecord(record, "SO #");
            // Cannot look up matching lines without a customer PO or SO.
            if (po.Length == 0 && so.Length == 0)
                return;

            // Middle-click shortcut: if this sale already has a sales-order PDF, just open it.
            if (!invoice && so.Length > 0)
            {
                string? existing = DataFiles.FindStoredSalesOrder(so);
                // Reopen the stored pick ticket instead of filling a new draft.
                if (existing != null)
                {
                    DataFiles.OpenPdf(existing, DataFiles.PdfKindSalesOrder, so);
                    return;
                }

                // Closed orders without a stored PDF still must not open Create Sales Order.
                if (!DataFiles.SaleCanEdit(record))
                {
                    ShowAddResultSafe("This sales order is closed and cannot be edited.");
                    return;
                }
            }

            var prefill = new InvoiceSalePrefill
            {
                Po = po,
                So = so,
                ItemCode = DataFiles.GetRecord(record, "Item Code"),
                CustomerCode = DataFiles.GetRecord(record, "Customer Code"),
                CustomerName = DataFiles.GetRecord(record, "Customer")
            };

            // Shift+click path: Create Invoice, stay on Sales.
            if (invoice)
            {
                AddSaleRecordToInvoice(record, this, stayOnPage);
                return;
            }

            var order = Navigator.Ensure<SalesOrder>(AppPage.SalesOrder);
            order.TryAddSale(prefill, error =>
            {
                // A customer mismatch should not jump away from this grid.
                if (error != null)
                {
                    ShowAddResultSafe(error);
                    return;
                }

                Navigator.GoTo(AppPage.SalesOrder);
            });
        }

        /// <summary>
        /// Show the add result on the UI thread. TryAddSale may finish from a callback
        /// after this form has been torn down or from a different thread.
        /// </summary>
        private void ShowAddResultSafe(string? error) => ShowAddResultOn(this, error);

        /// <summary>Toast on <paramref name="host"/>: error text, or a short success if the lines were added.</summary>
        private static void ShowAddResultOn(Control? host, string? error)
        {
            // TryAddSale can finish after the caller was closed.
            if (host == null || host.IsDisposed)
                return;
            // Callbacks may arrive off the UI thread.
            if (host.InvokeRequired)
            {
                host.BeginInvoke(() => ShowAddResultOn(host, error));
                return;
            }

            // Null error means the sale lines were added.
            if (error != null)
                ToastAlert.Error(host, error);
            else
                ToastAlert.Success(host, "The information was added.");
        }

        /// <summary>Read one visible cell by column heading. Unused by the click handlers; kept for callers that need a single field.</summary>
        private string CellText(int rowIndex, string header)
        {
            DataGridViewColumn? col = dataGridView1.Columns
                .Cast<DataGridViewColumn>()
                .FirstOrDefault(c => c.HeaderText.Equals(header, StringComparison.OrdinalIgnoreCase));
            // Hidden or renamed columns should not throw from a helper.
            if (col == null)
                return "";

            return dataGridView1.Rows[rowIndex].Cells[col.Index].Value?.ToString()?.Trim() ?? "";
        }
    }
}
