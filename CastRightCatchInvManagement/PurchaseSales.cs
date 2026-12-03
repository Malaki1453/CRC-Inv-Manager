namespace CastRightCatchInvManagement
{
    /// <summary>
    /// Purchases grid. Each row is a purchase line (PO, vendor, item, costs, dates).
    /// Toolbar New Purchase opens a blank purchase form. Double-click a row for View Details.
    /// Right-click Edit Product or Show PDF. Import Invoice PDF fills New Purchase from a vendor invoice.
    /// </summary>
    public partial class PurchaseSales : Form, INavigationPage
    {
        /// <summary>Wire the purchases grid, New Purchase, import, row edit, and PDF shortcut.</summary>
        public PurchaseSales()
        {
            InitializeComponent();
            UiStyle.ApplyDataPage(
                this,
                "Purchases",
                lblTitle,
                btnUpload,
                dataGridView1,
                "New Purchase",
                (_, _) => AddPurchase.OpenNew());
            UiStyle.AddDataPageAction(this, "Import Invoice PDF", (_, _) => AddPurchase.OpenImport());
            UiStyle.AddIdleSearchAction(this, "Import Invoice PDF", (_, _) => AddPurchase.OpenImport());
            UiStyle.BindRowEdit(
                dataGridView1,
                AddPurchase.OpenEdit,
                "Purchase",
                "Edit Product",
                ("Show PDF", ShowPurchasePdf));
            DataFiles.DataChanged += LoadTable;
            LoadTable();
        }

        /// <summary>Called when this page is shown or the Current/Old view changes. Reloads the grid.</summary>
        public void HighlightCurrentPage() => LoadTable();

        /// <summary>Fill the grid from purchases (live only, or archive + live when Old is on).</summary>
        private void LoadTable() => DataFiles.FillGrid(dataGridView1, DataFiles.PurchaseSales);

        /// <summary>Open the stored purchase PDF, or build one from the PO if it is missing.</summary>
        private void ShowPurchasePdf(Dictionary<string, string> record)
        {
            string po = DataFiles.GetRecord(record, "PO #").Trim();
            DataFiles.ShowPurchasePdf(po, () =>
            {
                string? path = PurchaseDocument.SaveFromPo(po);
                // No matching purchase lines, so there is nothing to draw.
                if (path == null)
                {
                    ToastAlert.Error(this, "Could not create a PDF for this purchase.");
                    return;
                }

                DataFiles.OpenPdf(path, DataFiles.PdfKindPurchase, po);
            });
        }
    }
}
