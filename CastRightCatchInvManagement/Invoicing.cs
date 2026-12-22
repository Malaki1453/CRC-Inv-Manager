namespace CastRightCatchInvManagement
{
    /// <summary>
    /// Invoice list. Double-click a row for View Details. Right-click Show PDF.
    /// </summary>
    public partial class Invoicing : Form, INavigationPage
    {
        /// <summary>Wire the invoices grid, Import Invoice PDF, and Show PDF.</summary>
        public Invoicing()
        {
            InitializeComponent();
            Navigator.Register(AppPage.Invoicing, this);
            UiStyle.ApplyDataPage(this, "Invoices", lblTitle, btnUpload, dataGridView1);
            UiStyle.AddDataPageAction(this, "Import Invoice PDF", (_, _) => InvoicePdf.OpenImport());
            UiStyle.AddIdleSearchAction(this, "Import Invoice PDF", (_, _) => InvoicePdf.OpenImport());
            dataGridView1.MultiSelect = true;
            dataGridView1.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            UiStyle.BindInvoiceSameCompanySelect(dataGridView1);
            UiStyle.BindRowEdit(
                dataGridView1,
                onEdit: null,
                "Invoice",
                "Edit",
                ("Show PDF", record => UiStyle.ShowInvoicePdf(this, record)),
                UiStyle.RowAction.Many("Review PDFs", _ => UiStyle.AttachInvoicePdfs(this, dataGridView1)),
                new UiStyle.RowAction(
                    "Receive Payment",
                    ReceivePayment,
                    DataFiles.CanMatchInvoicePayment));
            UiStyle.BindReceivePaymentColumn(dataGridView1);
            DataFiles.DataChanged += LoadTable;
            LoadTable();
        }

        /// <summary>Called when this page is shown or the Current/Old view changes. Reloads the grid.</summary>
        public void HighlightCurrentPage() => LoadTable();

        /// <summary>Fill the grid from invoices (live only, or archive + live when Old is on).</summary>
        private void LoadTable() => DataFiles.FillGrid(dataGridView1, DataFiles.Invoices);

        /// <summary>Match banking statement lines to this invoice.</summary>
        private void ReceivePayment(Dictionary<string, string> record)
        {
            ReceivePaymentForm.ShowFor(this, record);
        }
    }
}
