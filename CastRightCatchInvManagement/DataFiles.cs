using System.Globalization;
using System.Text.Json;

namespace CastRightCatchInvManagement
{
    /// <summary>
    /// Facade over inventory tables: grids, CSV import, PDFs, and numbering.
    /// Table names match SQLite tables. Pages should call this instead of SqliteInventory directly.
    /// </summary>
    public static class DataFiles
    {
        public const string PurchaseSales = "purchase_sales";
        public const string Sales = "sales";
        public const string Customers = "customers";
        public const string Vendors = "vendors";
        public const string ItemCodes = "item_codes";
        public const string Invoices = "invoices";
        public const string BankTransactions = "bank_transactions";
        public const string Debits = "debits";
        public const string Credits = "credits";
        public const string PendingChanges = "pending_changes";
        public const string PendingRowIdColumn = "Row Id";
        public const string RecordStatus = "Record Status";
        public const string RecordLive = "Live";
        public const string RecordWaitingAdd = "Waiting for confirmation to add";
        public const string RecordWaitingEdit = "Waiting for confirmation to edit";
        public const string RecordWaitingDelete = "Waiting for confirmation to delete";
        public const string StoredInvoicesFolderName = "Stored Invoices";
        public const string StoredSalesOrdersFolderName = "Stored Sales Orders";
        public const string PdfKindInvoice = "invoice";
        public const string PdfKindInvoiceSource = "invoice_source";
        /// <summary>Original invoice PDF kept while an edit waits in Review.</summary>
        public const string PdfKindInvoicePrevious = "invoice_previous";
        public const string PdfKindSalesOrder = "sales_order";
        public const string PdfKindPurchase = "purchase";
        public const string PdfKindPurchaseInvoice = "purchase_invoice";
        public const string PdfKindSale = "sale";
        public const string RoutingNumber = "Routing Number";
        public const string AccountNumber = "Account Number";
        public const string BankAccountsColumn = "Bank Accounts";
        public const string OtherChargesColumn = "Other Charges Json";
        public const string OtherChargePerPound = "Per pound";
        public const string OtherChargeFlat = "Flat rate";
        public const string ShippingAddressColumn = "Shipping Address";
        public const string ShelfLifeMonthsColumn = "Shelf Life Months";
        public const string SaleByDateColumn = "Sale By Date";
        public const string MinimumProfitColumn = "Minimum Profit";
        public const string DefaultMinimumProfitKey = "default_minimum_profit";
        public const decimal FallbackMinimumProfit = 0.05m;
        public const string OverrideMinimumProfitColumn = "Override Minimum Profit";
        public const string InvoiceLinesColumn = "Lines Json";
        public const string InvoiceDateColumn = "Invoice Date";
        public const string InvoiceTaxModeColumn = "Tax Mode";
        public const string InvoiceTypeColumn = "Type";
        public const string InvoiceTypeIssued = "Issued";
        public const string InvoiceTypeReceived = "Received";
        public const string FreightCompanyColumn = "Freight Company";
        public const string FreightTermsColumn = "Freight Terms";
        public const string PaymentTermColumn = "Payment Term";

        public static readonly string[] All =
        {
            PurchaseSales,
            Sales,
            Customers,
            Vendors,
            ItemCodes,
            Invoices,
            BankTransactions,
            Debits,
            Credits
        };

        /// <summary>Legacy CSV name for a table in the current term: {table}_{yyyy-MM-dd}.csv.</summary>
        public static string GetFileName(string baseName)
        {
            DateTime start = AppState.TermStartDate ?? DateTime.Today;
            return $"{baseName}_{start:yyyy-MM-dd}.csv";
        }

        /// <summary>True when this PC has a local leftover-CSV folder (local-SQLite build only).</summary>
        private static bool UsingLocalFolder() =>
            !DataLink.UseInventoryServer &&
            !string.IsNullOrWhiteSpace(AppState.InventoryFolder) &&
            Directory.Exists(AppState.InventoryFolder);

        /// <summary>Full path of that leftover CSV inside the chosen inventory folder.</summary>
        public static string GetPath(string baseName)
        {
            // Hosted builds keep inventory files on the server; leftover CSVs are local-SQLite only.
            if (!UsingLocalFolder())
                throw new InvalidOperationException(AppLock.NeedStoreMessage());

            return Path.Combine(AppState.InventoryFolder!, GetFileName(baseName));
        }

        /// <summary>True when a live server session (or a local folder in the local-SQLite build) can serve inventory tables.</summary>
        public static bool HasStore() => AppLock.HasFolder();

        /// <summary>True when the live database exists locally, or when a remote session is connected.</summary>
        public static bool Exists(string baseName)
        {
            // Hosted builds never look for a local folder; the server owns the tables.
            if (DataLink.UseInventoryServer)
            {
                if (!DataLink.IsRemote)
                    return false;
                SqliteInventory.EnsureCreated();
                return true;
            }

            // InventoryFolder is blank in local mode: no database file can exist until a folder is chosen.
            if (!UsingLocalFolder())
                return false;

            SqliteInventory.EnsureCreated();
            return SqliteInventory.GetPath() != null;
        }

        /// <summary>Newest leftover CSV for this table in the folder, by parsed term date.</summary>
        public static string? FindCurrentFile(string baseName)
        {
            // Hosted builds and a missing local folder: leftover CSVs cannot exist.
            if (!UsingLocalFolder())
                return null;

            var matches = Directory.GetFiles(AppState.InventoryFolder!, baseName + "_*.csv");

            DateTime bestDate = DateTime.MinValue;
            // Newest leftover CSV whose name parsed as table_yyyy-MM-dd.csv.
            string? bestPath = null;

            // path is one leftover CSV in the inventory folder matching this table prefix.
            foreach (var path in matches)
            {
                // Filename is a live table_yyyy-MM-dd.csv: skip archived or unparseable names.
                if (TryParseStartDate(Path.GetFileName(path), baseName, out var date))
                {
                    // This CSV's term date is at least as new as the current winner: keep the newest leftover.
                    if (date >= bestDate)
                    {
                        bestDate = date;
                        bestPath = path;
                    }
                }
            }

            return bestPath;
        }

        /// <summary>Set TermStartDate from the newest SQLite term, or leftover CSV names if the database is empty.</summary>
        public static void SyncTermStartFromFiles()
        {
            DateTime? latest = SqliteInventory.LatestTerm();

            // Empty new databases still inherit a term from leftover CSVs in the folder.
            if (latest == null && UsingLocalFolder())
            {
                foreach (var baseName in All)
                {
                    // path is a leftover CSV for this table that may still encode a term date.
                    foreach (var path in Directory.GetFiles(AppState.InventoryFolder!, baseName + "_*.csv"))
                    {
                        // Name parses and is newer than the current latest: inherit the newest leftover term.
                        if (TryParseStartDate(Path.GetFileName(path), baseName, out var date) &&
                            (latest == null || date > latest))
                            latest = date;
                    }
                }
            }

            // A term was found in SQLite or leftover CSVs: persist it so later pages are not undated.
            if (latest != null)
            {
                AppState.TermStartDate = latest;
                AppLock.SaveSettings();
            }
        }

        /// <summary>CSV names that have no matching table yet, after syncing the term date.</summary>
        public static List<string> GetMissingFiles()
        {
            SyncTermStartFromFiles();

            var missing = new List<string>();
            foreach (var file in All)
            {
                // This table has no live database yet: list its expected leftover CSV name for CreateMissingFiles.
                if (!Exists(file))
                    missing.Add(GetFileName(file));
            }

            return missing;
        }

        /// <summary>SQLite table used by a navigation page, or empty for pages that are not tables.</summary>
        public static string GetPageFileBaseName(AppPage page)
        {
            return page switch
            {
                AppPage.PurchaseSales => PurchaseSales,
                AppPage.AddPurchase => PurchaseSales,
                AppPage.Sales => Sales,
                AppPage.SalesOrder => Sales,
                AppPage.Customers => Customers,
                AppPage.AddCustomer => Customers,
                AppPage.Vendors => Vendors,
                AppPage.AddVendor => Vendors,
                AppPage.ItemCodes => ItemCodes,
                AppPage.AddItemCode => ItemCodes,
                AppPage.Invoicing => Invoices,
                AppPage.Banking => BankTransactions,
                AppPage.Debits => Debits,
                AppPage.Credits => Credits,
                _ => ""
            };
        }

        /// <summary>Status-bar file label for the page currently on screen.</summary>
        public static string? GetActiveFileName()
        {
            return GetDisplayedFileName(Navigator.CurrentPage);
        }

        /// <summary>Status-bar label: live db + table + term, or archive + live when Old is on.</summary>
        public static string? GetDisplayedFileName(AppPage page)
        {
            string baseName = GetPageFileBaseName(page);
            // Page is Help/Settings/etc. with no SQLite table: status bar would show a blank table name.
            if (string.IsNullOrWhiteSpace(baseName))
                return null;

            // Old Inventory is on and this table has archive rows: show archive + live so the toggle is obvious.
            if (SqliteInventory.UsingArchive(baseName))
                return $"{SqliteInventory.ArchiveFileName} + {SqliteInventory.FileName}  ·  {baseName}";

            string term = (AppState.TermStartDate ?? DateTime.Today).ToString("yyyy-MM-dd");
            return $"{SqliteInventory.FileName}  ·  {baseName}  ·  {term}";
        }

        /// <summary>Live database path, or the archive path while Old Inventory is on.</summary>
        public static string? GetActiveFilePath()
        {
            return AppState.ViewingOldInventory
                ? SqliteInventory.GetArchivePath()
                : SqliteInventory.GetPath();
        }

        /// <summary>True when the live or archive database file exists for the current view.</summary>
        public static bool ActiveFileExists()
        {
            return GetActiveFilePath() != null;
        }

        /// <summary>Folder for leftover invoice PDFs next to the database, or null if no folder is chosen.</summary>
        public static string? GetStoredInvoicesFolder()
        {
            // Hosted builds store PDFs in the server database, not a local folder.
            if (!UsingLocalFolder())
                return null;

            return Path.Combine(AppState.InventoryFolder!, StoredInvoicesFolderName);
        }

        /// <summary>Create the Stored Invoices folder when a data folder is selected.</summary>
        public static void EnsureStoredInvoicesFolder()
        {
            // Stored Invoices directory next to the database, or null when no folder is chosen.
            string? path = GetStoredInvoicesFolder();
            // No data folder selected: CreateDirectory would throw on a null path.
            if (path == null)
                return;

            Directory.CreateDirectory(path);
        }

        /// <summary>Open the stored invoice PDF for this number, or explain why none was found.</summary>
        public static void OpenStoredInvoice(string? invoiceNumber)
        {
            // Trimmed invoice number used to look up the stored PDF.
            string key = (invoiceNumber ?? "").Trim();
            // Invoice number is blank: searching would later show a misleading "not found".
            if (key.Length == 0)
            {
                MessageBox.Show(
                    "This row has no invoice number.",
                    "Invoice",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            // Temp viewer file or leftover disk PDF for this invoice number.
            string? path = FindStoredPdf(PdfKindInvoice, key);
            // No invoice PDF in the database or leftover folder: OpenPdf would crash on a null path.
            if (path == null)
            {
                MessageBox.Show(
                    $"No stored PDF was found for invoice {key}.",
                    "Invoice Not Found",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            OpenPdf(path, PdfKindInvoice, key);
        }

        /// <summary>Disk or database path of a stored sales-order PDF, or null.</summary>
        public static string? FindStoredSalesOrder(string? soNumber)
        {
            return FindStoredPdf(PdfKindSalesOrder, soNumber);
        }

        /// <summary>Store a PDF in the database and write a temp copy for the in-app viewer.</summary>
        public static string SaveStoredPdf(string kind, string key, string fileName, byte[] content)
        {
            SqliteInventory.SavePdf(kind, key, fileName, content);
            return WritePdfViewFile(kind, fileName, content, key);
        }

        /// <summary>
        /// Drop the previous stored PDF when the document number changed, then overwrite this key
        /// so edits replace the file the viewer opens.
        /// </summary>
        public static string ReplaceStoredPdf(
            string kind,
            string key,
            string fileName,
            byte[] content,
            string? previousKey = null)
        {
            key = (key ?? "").Trim();
            RetireStoredPdf(kind, previousKey, key);
            DeleteStoredPdf(kind, key);
            return SaveStoredPdf(kind, key, fileName, content);
        }

        /// <summary>
        /// Copy the current invoice PDF to invoice_previous once, so a rejected Review
        /// edit can put the old file back. A second save while still waiting keeps that original.
        /// </summary>
        public static void RememberInvoicePdf(string? key)
        {
            key = (key ?? "").Trim();
            if (key.Length == 0 || HasStoredPdf(PdfKindInvoicePrevious, key))
                return;
            var stored = SqliteInventory.TryGetPdf(PdfKindInvoice, key);
            if (stored == null || stored.Value.Content.Length == 0)
                return;
            SaveStoredPdf(
                PdfKindInvoicePrevious,
                key,
                stored.Value.FileName,
                stored.Value.Content);
        }

        /// <summary>Drop the Review backup for this invoice number.</summary>
        public static void ForgetInvoicePdfBackup(string? key) =>
            DeleteStoredPdf(PdfKindInvoicePrevious, key);

        /// <summary>Replace the current invoice PDF with the Review backup. True when a backup existed.</summary>
        public static bool RestoreInvoicePdfBackup(string? key)
        {
            key = (key ?? "").Trim();
            if (key.Length == 0)
                return false;
            var stored = SqliteInventory.TryGetPdf(PdfKindInvoicePrevious, key);
            if (stored == null || stored.Value.Content.Length == 0)
                return false;
            ReplaceStoredPdf(PdfKindInvoice, key, stored.Value.FileName, stored.Value.Content);
            DeleteStoredPdf(PdfKindInvoicePrevious, key);
            return true;
        }

        /// <summary>Remove a stored PDF when the document number was renamed.</summary>
        public static void RetireStoredPdf(string kind, string? previousKey, string key)
        {
            previousKey = (previousKey ?? "").Trim();
            key = (key ?? "").Trim();
            if (previousKey.Length == 0 ||
                previousKey.Equals(key, StringComparison.OrdinalIgnoreCase))
                return;
            DeleteStoredPdf(kind, previousKey);
        }

        /// <summary>Remove a stored PDF from the database, leftover disk copy, and temp viewer files.</summary>
        public static void DeleteStoredPdf(string kind, string? key)
        {
            key = (key ?? "").Trim();
            // Document number is blank: deleting by an empty key would match unrelated PDFs.
            if (key.Length == 0)
                return;

            // Leftover invoice or sales-order PDF on disk for this kind and number.
            string? disk = FindPdfOnDisk(kind, key);
            SqliteInventory.DeletePdf(kind, key);
            // A leftover file was found: the database row is gone, but the disk copy would re-import later.
            if (disk != null)
            {
                try
                {
                    // Leftover file is still present: File.Delete throws if it vanished between Find and Delete.
                    if (File.Exists(disk))
                        File.Delete(disk);
                }
                // Leftover may be locked or in use; the database row is already gone so the disk copy can stay.
                catch
                {
                }
            }

            try
            {
                string folder = PdfViewFolder();
                // Temp PdfView folder is missing: GetFiles would throw and there is nothing to clean up.
                if (!Directory.Exists(folder))
                    return;
                string prefix = (kind ?? "").Trim() + "-";
                // path is a temp viewer PDF under LocalApplicationData\...\PdfView.
                foreach (var path in Directory.GetFiles(folder, "*.pdf"))
                {
                    string name = Path.GetFileName(path);
                    // Temp file is not this PDF kind: deleting it would wipe other kinds' viewer copies.
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    // File name does not include this document number: would delete other documents of the same kind.
                    if (!name.Contains(key, StringComparison.OrdinalIgnoreCase))
                        continue;
                    File.Delete(path);
                }
            }
            // Viewer copies are disposable temps; a locked file must not fail the database delete.
            catch
            {
            }
        }

        /// <summary>True when the database already has a PDF for this kind and key.</summary>
        public static bool HasStoredPdf(string kind, string? key) =>
            SqliteInventory.HasPdf(kind, (key ?? "").Trim());

        /// <summary>Attached vendor invoice PDF, or the generated purchase PDF, for this PO.</summary>
        public static string? FindPurchaseViewPdf(string? po)
        {
            return FindStoredPdf(PdfKindPurchaseInvoice, po) ??
                   FindStoredPdf(PdfKindPurchase, po);
        }

        /// <summary>Open an attached purchase invoice, else redraw the generated PDF, else offer to create one.</summary>
        public static void ShowPurchasePdf(string po, Action? create)
        {
            po = (po ?? "").Trim();
            // PO number is blank: there is no document number to look up or generate.
            if (po.Length == 0)
            {
                MessageBox.Show(
                    "This row has no number to open a PDF.",
                    "PDF",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            // Vendor invoice PDF imported for this PO, if one exists.
            string? attached = FindStoredPdf(PdfKindPurchaseInvoice, po);
            // An attached vendor invoice exists: prefer it over the generated purchase PDF.
            if (attached != null)
            {
                OpenPdf(attached, PdfKindPurchaseInvoice, po);
                return;
            }

            ShowPdf(PdfKindPurchase, po, "purchase " + po, create, refresh: true);
        }

        /// <summary>Resolve a stored PDF from the database, importing a leftover disk file if needed.</summary>
        public static string? FindStoredPdf(string kind, string? key)
        {
            key = (key ?? "").Trim();
            // Document number is blank: an empty key would match the wrong PDF or every leftover.
            if (key.Length == 0)
                return null;
            // No live server session (or local folder in the local-SQLite build): nothing to search.
            if (!HasStore())
                return null;

            // Database blob and filename if this kind+key was already imported.
            var stored = SqliteInventory.TryGetPdf(kind, key);
            // PDF is already in the database: write a temp viewer copy instead of re-reading leftover disk files.
            if (stored != null)
                return WritePdfViewFile(kind, stored.Value.FileName, stored.Value.Content, key);

            // Leftover PDF on disk for this kind and document number.
            string? disk = FindPdfOnDisk(kind, key);
            // No leftover file either: nothing to import or open.
            if (disk == null)
                return null;

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(disk);
                SqliteInventory.SavePdf(kind, key, Path.GetFileName(disk), bytes);
            }
            // Locked leftover files can still be opened from disk.
            catch
            {
                return disk;
            }

            return WritePdfViewFile(kind, Path.GetFileName(disk), bytes, key);
        }

        /// <summary>Stored PDF bytes for this kind and number, or null when none is on file.</summary>
        public static byte[]? TryLoadStoredPdfBytes(string kind, string key)
        {
            key = (key ?? "").Trim();
            if (key.Length == 0 || !HasStore())
                return null;

            var stored = SqliteInventory.TryGetPdf(kind, key);
            if (stored != null && stored.Value.Content.Length > 0)
                return stored.Value.Content;

            string? disk = FindPdfOnDisk(kind, key);
            if (disk == null || !File.Exists(disk))
                return null;
            try
            {
                byte[] bytes = File.ReadAllBytes(disk);
                return bytes.Length == 0 ? null : bytes;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Write the stored PDF for this kind and number to destPath once.
        /// Does not create a unique viewer temp name.
        /// </summary>
        public static bool TryExportStoredPdf(string kind, string key, string destPath)
        {
            byte[]? bytes = TryLoadStoredPdfBytes(kind, key);
            if (bytes == null || string.IsNullOrWhiteSpace(destPath))
                return false;
            string? folder = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrWhiteSpace(folder))
                Directory.CreateDirectory(folder);
            File.WriteAllBytes(destPath, bytes);
            return true;
        }

        /// <summary>
        /// Open a stored PDF, or ask to create one when none is on file.
        /// Pass <paramref name="refresh"/> to redraw CRC letterhead PDFs so a newer logo is stored.
        /// </summary>
        public static void ShowPdf(string kind, string key, string label, Action? create, bool refresh = false)
        {
            key = (key ?? "").Trim();
            // Document number is blank: cannot look up or create a PDF without a number.
            if (key.Length == 0)
            {
                MessageBox.Show(
                    "This row has no number to open a PDF.",
                    "PDF",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            // Redraw from live rows so letterhead (boat lockup) matches the current build.
            if (refresh && create != null)
            {
                create.Invoke();
                return;
            }

            // Temp viewer path of the stored PDF, or null if none is on file.
            string? path = FindStoredPdf(kind, key);
            // A stored PDF was found: open it instead of prompting to create a duplicate.
            if (path != null)
            {
                OpenPdf(path, kind, key);
                return;
            }

            if (create != null)
            {
                create.Invoke();
                return;
            }

            MessageBox.Show(
                "No PDF was found for " + label + ".",
                "PDF",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        /// <summary>Find a leftover invoice or sales-order PDF on disk by document number.</summary>
        private static string? FindPdfOnDisk(string kind, string key)
        {
            string? folder = kind == PdfKindInvoice
                ? GetStoredInvoicesFolder()
                : GetStoredSalesOrdersFolder();
            // Leftover folder path is missing or not created yet: GetFiles would throw.
            if (folder == null || !Directory.Exists(folder))
                return null;

            var files = Directory.GetFiles(folder, "*.pdf");
            // Looking for an invoice leftover: invoices match by number-in-filename, not the "Sales Order {key}" prefix.
            if (kind == PdfKindInvoice)
            {
                // path is a leftover invoice PDF whose stem may contain the invoice number.
                return files.FirstOrDefault(path =>
                    Path.GetFileNameWithoutExtension(path)
                        .Contains(key, StringComparison.OrdinalIgnoreCase));
            }

            string prefix = "Sales Order " + key;
            return files.FirstOrDefault(path =>
            {
                string name = Path.GetFileNameWithoutExtension(path);
                return name.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                       name.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase) ||
                       name.StartsWith(prefix + " -", StringComparison.OrdinalIgnoreCase);
            });
        }

        /// <summary>LocalApplicationData folder for temp copies the in-app PDF viewer opens.</summary>
        private static string PdfViewFolder() =>
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CastRightCatchInvManagement",
                "PdfView");

        /// <summary>Temp file for the in-app viewer only. The database stays the stored copy.</summary>
        private static string WritePdfViewFile(string kind, string fileName, byte[] content, string? key = null)
        {
            Directory.CreateDirectory(PdfViewFolder());
            string safe = string.Join("_", (fileName ?? "document.pdf").Split(Path.GetInvalidFileNameChars()));
            // Sanitized name was all invalid chars: WriteAllBytes needs a usable file name.
            if (safe.Length == 0)
                safe = "document.pdf";
            // Sanitized name has no .pdf extension: the viewer and GetFiles("*.pdf") expect a PDF suffix.
            if (!safe.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                safe += ".pdf";
            string prefix = string.IsNullOrWhiteSpace(kind) ? "pdf" : kind.Trim();
            string keyPart = string.IsNullOrWhiteSpace(key)
                ? ""
                : string.Join("_", key.Split(Path.GetInvalidFileNameChars())) + "-";
            // Unique temp name so WebView2 does not keep showing a previous save of the same document.
            string path = Path.Combine(
                PdfViewFolder(),
                prefix + "-" + keyPart + DateTime.Now.Ticks.ToString("x") + "-" + safe);
            File.WriteAllBytes(path, content);
            return path;
        }

        /// <summary>Existing SO # already assigned to this customer for any of the given purchase lots.</summary>
        public static string? FindExistingSalesOrderNumber(
            IEnumerable<string> purchaseOrders,
            string? customerCode,
            string? customerName)
        {
            var pos = new HashSet<string>(
                purchaseOrders
                    .Select(NormalizePo)
                    .Where(po => po.Length > 0),
                StringComparer.OrdinalIgnoreCase);
            // No usable purchase-order numbers after normalize: scanning sales would match nothing useful.
            if (pos.Count == 0)
                return null;

            // record is one visible sales row that may already hold an SO # for these lots.
            foreach (var record in ReadRecords(Sales))
            {
                // Sale is not this customer: another customer's SO on the same PO would be reused incorrectly.
                if (!MatchesCustomer(record, customerCode, customerName))
                    continue;
                // Sale's customer PO is not in the requested lots: would return an SO from a different purchase.
                if (!pos.Contains(NormalizePo(SalePo(record))))
                    continue;

                string so = GetRecord(record, "SO #").Trim();
                // This sale already has an SO #: reuse it instead of assigning a new number.
                if (so.Length > 0)
                    return so;
            }

            return null;
        }

        /// <summary>Write a generated PDF (aging statement and similar) to the viewer temp folder and open it.</summary>
        public static void OpenGeneratedPdf(byte[] content, string fileName, string title)
        {
            string path = WritePdfViewFile("statement", fileName, content);
            PdfViewForm.ShowDocument(path, title);
        }

        /// <summary>Open a PDF in the in-app viewer, inferring kind and key from the file name when omitted.</summary>
        public static void OpenPdf(string path, string? kind = null, string? key = null)
        {
            // path is the PDF file the in-app viewer should open; kind/key are optional document type and number.
            DescribePdf(path, out string title, out string? inferredKind, out string? inferredKey);
            kind ??= inferredKind;
            key ??= inferredKey;
            if (!string.IsNullOrWhiteSpace(kind) && !string.IsNullOrWhiteSpace(key))
                title = FriendlyPdfTitle(kind, key, title);
            PdfViewForm.ShowDocument(path, title, kind, key);
        }

        /// <summary>Short viewer title from stored kind and document number, not the temp file name.</summary>
        private static string FriendlyPdfTitle(string kind, string key, string fallback)
        {
            key = key.Trim();
            if (kind.Equals(PdfKindPurchase, StringComparison.OrdinalIgnoreCase))
                return "Purchase " + key;
            if (kind.Equals(PdfKindSalesOrder, StringComparison.OrdinalIgnoreCase))
                return "Sales order " + key;
            if (kind.Equals(PdfKindInvoice, StringComparison.OrdinalIgnoreCase))
                return "Invoice " + key;
            if (kind.Equals(PdfKindSale, StringComparison.OrdinalIgnoreCase))
                return "Sale " + key;
            return string.IsNullOrWhiteSpace(fallback) ? key : fallback;
        }

        /// <summary>Infer invoice vs sales-order title, kind, and document number from path and file name.</summary>
        public static void DescribePdf(string path, out string title, out string? kind, out string? key)
        {
            // path is the PDF being opened; kind/key are inferred invoice vs sales-order type and document number.
            string stem = Path.GetFileNameWithoutExtension(path) ?? "";
            string folder = Path.GetFileName(Path.GetDirectoryName(path) ?? "") ?? "";
            title = stem.Length > 0 ? stem : "PDF";
            kind = null;
            key = null;

            bool invoice = folder.Equals(StoredInvoicesFolderName, StringComparison.OrdinalIgnoreCase) ||
                           stem.StartsWith("Invoice ", StringComparison.OrdinalIgnoreCase);
            bool salesOrder = folder.Equals(StoredSalesOrdersFolderName, StringComparison.OrdinalIgnoreCase) ||
                              stem.StartsWith("Sales Order ", StringComparison.OrdinalIgnoreCase);

            // Path looks like a stored invoice: set kind/key so the viewer title and save-back use invoice, not SO.
            if (invoice)
            {
                kind = PdfKindInvoice;
                key = KeyAfterPrefix(stem, "Invoice ");
                // Number was parsed after "Invoice ": title should be "Invoice {number}", not the raw filename.
                if (key.Length > 0)
                    title = "Invoice " + key;
            }
            // Not an invoice, but the path looks like a sales order: same kind/key inference for SO viewer titles.
            else if (salesOrder)
            {
                kind = PdfKindSalesOrder;
                key = KeyAfterPrefix(stem, "Sales Order ");
                // Number was parsed after "Sales Order ": title should be "Sales Order {number}".
                if (key.Length > 0)
                    title = "Sales Order " + key;
            }
        }

        /// <summary>Document number after a prefix such as "Invoice ", stopping at " - ".</summary>
        private static string KeyAfterPrefix(string stem, string prefix)
        {
            // Filename does not start with the expected prefix: the rest of the stem is not a document number.
            if (!stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return "";

            string rest = stem[prefix.Length..].Trim();
            int dash = rest.IndexOf(" - ", StringComparison.Ordinal);
            // " - " appears after the prefix (customer/vendor suffix): the document number is only the part before the dash.
            if (dash >= 0)
                rest = rest[..dash];
            return rest.Trim();
        }

        /// <summary>Open the stored sales-order PDF, or explain why none was found.</summary>
        public static void OpenStoredSalesOrder(string? soNumber)
        {
            // Temp viewer path of the stored sales-order PDF, or null if none is on file.
            string? path = FindStoredSalesOrder(soNumber);
            // No stored SO PDF: tell the user why instead of crashing OpenPdf.
            if (path == null)
            {
                // Trimmed sales-order number used in the not-found message.
                string key = (soNumber ?? "").Trim();
                // SO number itself is blank: "not found for sales order {blank}" is worse than "row has no number".
                if (key.Length == 0)
                {
                    MessageBox.Show(
                        "This row has no sales order number.",
                        "Sales Order",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                MessageBox.Show(
                    $"No stored PDF was found for sales order {key}.",
                    "Sales Order Not Found",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            OpenPdf(path, PdfKindSalesOrder, soNumber);
        }

        /// <summary>Folder for leftover sales-order PDFs next to the database, or null if no folder is chosen.</summary>
        public static string? GetStoredSalesOrdersFolder()
        {
            // Hosted builds store PDFs in the server database, not a local folder.
            if (!UsingLocalFolder())
                return null;

            return Path.Combine(AppState.InventoryFolder!, StoredSalesOrdersFolderName);
        }

        /// <summary>Create the Stored Sales Orders folder when a data folder is selected.</summary>
        public static void EnsureStoredSalesOrdersFolder()
        {
            // Stored Sales Orders directory next to the database, or null when no folder is chosen.
            string? path = GetStoredSalesOrdersFolder();
            // No data folder selected: CreateDirectory would throw on a null path.
            if (path == null)
                return;

            Directory.CreateDirectory(path);
        }

        /// <summary>Create the database, import leftover CSVs/PDFs, and default the term date if needed.</summary>
        public static void EnsureFilesExistOrAsk()
        {
            // Hosted builds never create local folders/CSVs; the server already owns the DB.
            if (DataLink.UseInventoryServer)
            {
                if (DataLink.IsRemote)
                    SqliteInventory.EnsureCreated();
                return;
            }

            // No local folder chosen: EnsureCreated/Import would have nowhere to put files.
            if (!UsingLocalFolder())
                return;

            Accounts.EnsureFile();
            // Term date was never set: CSV names and roll-over need a start date, so default to today.
            if (AppState.TermStartDate == null)
            {
                AppState.TermStartDate = DateTime.Today;
                AppLock.SaveSettings();
            }

            SqliteInventory.EnsureCreated();
            SqliteInventory.ImportCsvsIfEmpty();
            SqliteInventory.ImportPdfsFromFolders();
            SyncTermStartFromFiles();
        }

        /// <summary>Ensure each named table exists with its expected columns.</summary>
        public static void CreateMissingFiles(IEnumerable<string> missingBaseNames)
        {
            SqliteInventory.EnsureCreated();
            foreach (var baseName in missingBaseNames)
                SqliteInventory.EnsureColumns(baseName);
        }

        /// <summary>Canonical CSV/SQLite column list for a table, used to create schema and validate imports.</summary>
        public static string GetExpectedHeader(string baseName)
        {
            return baseName switch
            {
                PurchaseSales =>
                    "PO #,Vendor Code,Vendor,Location,Item Code,Description,COO,Pack Size,CS,Volume,Price Paid / LB,Overhead / LB,Freight / LB,Freight Company,Freight Terms,Forwarder / LB,Other / LB,Other Charges Json,Total Cost / LB,Total Cost,Agreement Date,Expected Ship Date,Vendor Due Date,Ship Date,Arrival Date,Forwarder,Logistics,Status,Sale By Date,Override Minimum Profit,Record Status",

                Sales =>
                    "PO #,SO #,Customer Code,Customer,Item Code,Description,COO,Pack Size,CS,Volume,Sell Price / LB,Amount,Ship Date,Due Date,Invoice #,Paid,Status,Freight Company,Freight Terms,Payment Term,Overhead / LB,Freight / LB,Other / LB,Other Charges Json,Record Status",

                Customers =>
                    "Code,Name,Company,Established,Terms,Credit Limit,Contact Name,Address,Shipping Address,Email,Phone,Current Balance,Notes,Description,Routing Number,Account Number,Bank Accounts,Record Status",

                Vendors =>
                    "Code,Name,Company,Type,Terms,Amount,Phone,Contact Name,Current Balance,Notes,Description,Finalized,Routing Number,Account Number,Bank Accounts,Record Status",

                ItemCodes =>
                    "Code,Description,COO,Farmed / Wild,Fresh / Frozen,Proc Country,Species,Scientific Name,Pack Size,Shelf Life Months,Minimum Profit,Record Status",

                Invoices =>
                    "Invoice #,Type,SO #,PO #,Customer Code,Customer,Vendor Code,Vendor,Ship Date,Due Date,Amount,Paid,Outstanding,Status,Payment Date,Payment Method,Invoice Date,Terms,Ship Via,Sales Rep,Sold To,Ship To,Discount,Freight,Freight Company,Tax,Tax Mode,Lines Json,Record Status",

                BankTransactions =>
                    "Date,Amount,Method,Reference,Invoice #,SO #,Customer Code,Notes,Status,Category,Record Status",

                Debits =>
                    "Debit #,Date Submitted,Vendor Code,Vendor,PO #,Date Received,Date of Issue,Item Code,Description,Reason,LBS Received,Price / LB,Value,LBS Claimed,Claim Value,Claim %,Sales Rep,Vendor Approved,Notes,Record Status",

                Credits =>
                    "Credit #,Date Submitted,Customer Code,Customer,Invoice #,Date Received,Date of Issue,Item Code,Description,Reason,LBS Received,Price / LB,Value,LBS Claimed,Claim Value,Claim %,Contact,Approved,Notes,Record Status",

                PendingChanges =>
                    "Table,Action,Summary,Match Json,Before Json,After Json,Row Id,Requested By,Requested At,Status,Reviewed By,Reviewed At",

                _ => ""
            };
        }

        /// <summary>Rows this user is allowed to see. Blocked parties/products and hidden columns are omitted.</summary>
        public static List<Dictionary<string, string>> VisibleRecords(string baseName) =>
            ReadRecords(baseName);

        /// <summary>Visible rows for a table, adding newer customer/vendor columns when missing.</summary>
        public static List<Dictionary<string, string>> ReadRecords(string baseName)
        {
            // No local folder and no live server session: Read would fail; empty list is safer for grids.
            if (!HasStore())
                return new List<Dictionary<string, string>>();

            // Reading customers: older DBs lack Address/Email/etc.; add those columns before Read.
            if (baseName == Customers)
                EnsureCustomerColumns();
            // Reading vendors: same schema backfill for vendor extra columns.
            if (baseName == Vendors)
                EnsureFileColumns(Vendors, "Company", "Phone", "Current Balance", "Notes", "Description", RoutingNumber, AccountNumber, BankAccountsColumn);
            if (baseName == ItemCodes)
                EnsureItemColumns();
            if (baseName == PurchaseSales)
                EnsurePurchaseColumns();
            if (baseName == Sales)
                EnsureSalesColumns();

            return SqliteInventory.Read(baseName);
        }

        /// <summary>Every row, including blocked ones. Used for numbering and unique-code checks.</summary>
        public static List<Dictionary<string, string>> ReadAllRecords(string baseName)
        {
            // No local folder and no live server session: unrestricted read still needs a store.
            if (!HasStore())
                return new List<Dictionary<string, string>>();
            return SqliteInventory.ReadUnrestricted(baseName);
        }

        /// <summary>Cell text for a column, or empty when the key is missing.</summary>
        public static string GetRecord(Dictionary<string, string> record, string column)
        {
            return record.TryGetValue(column, out var value) ? value ?? "" : "";
        }

        /// <summary>Add customer columns that older databases may not have yet.</summary>
        public static void EnsureCustomerColumns() =>
            EnsureFileColumns(
                Customers,
                "Address",
                ShippingAddressColumn,
                "Email",
                "Phone",
                "Company",
                "Credit Limit",
                "Current Balance",
                "Notes",
                "Description",
                RoutingNumber,
                AccountNumber,
                BankAccountsColumn);

        /// <summary>One customer warehouse used as a Ship To choice.</summary>
        public readonly record struct CustomerWarehouse(string Name, string Address);

        /// <summary>Billing address stored in Address.</summary>
        public static string CustomerBillingAddress(Dictionary<string, string> record) =>
            GetRecord(record, "Address").Trim();

        /// <summary>First warehouse address, or billing when none are on file.</summary>
        public static string CustomerShippingAddress(Dictionary<string, string> record)
        {
            var warehouses = CustomerWarehouses(record);
            if (warehouses.Count > 0)
                return warehouses[0].Address;
            return CustomerBillingAddress(record);
        }

        /// <summary>Warehouse list stored in Shipping Address (JSON, or one legacy plain address).</summary>
        public static List<CustomerWarehouse> CustomerWarehouses(Dictionary<string, string> record)
        {
            string raw = GetRecord(record, ShippingAddressColumn).Trim();
            var list = new List<CustomerWarehouse>();
            if (raw.Length == 0)
                return list;
            if (raw.StartsWith('['))
            {
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in doc.RootElement.EnumerateArray())
                        {
                            string name = "";
                            string address = "";
                            if (el.ValueKind == JsonValueKind.String)
                                address = (el.GetString() ?? "").Trim();
                            else if (el.ValueKind == JsonValueKind.Object)
                            {
                                if (el.TryGetProperty("Name", out var n) || el.TryGetProperty("name", out n))
                                    name = (n.GetString() ?? "").Trim();
                                if (el.TryGetProperty("Address", out var a) || el.TryGetProperty("address", out a))
                                    address = (a.GetString() ?? "").Trim();
                            }

                            if (address.Length > 0)
                                list.Add(new CustomerWarehouse(name, address));
                        }

                        return list;
                    }
                }
                catch
                {
                    // Corrupt JSON still has to round-trip as a single address.
                }
            }

            list.Add(new CustomerWarehouse("", raw));
            return list;
        }

        /// <summary>JSON for Shipping Address, or blank when the customer has no warehouses.</summary>
        public static string FormatCustomerWarehouses(IEnumerable<CustomerWarehouse> warehouses)
        {
            var list = new List<CustomerWarehouse>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in warehouses)
            {
                string address = (item.Address ?? "").Trim();
                if (address.Length == 0 || !seen.Add(address))
                    continue;
                list.Add(new CustomerWarehouse((item.Name ?? "").Trim(), address));
            }

            return list.Count == 0 ? "" : JsonSerializer.Serialize(list);
        }

        /// <summary>Bank account names stored on a customer or vendor for later payment matching.</summary>
        public static List<string> PartyBankAccounts(Dictionary<string, string> record)
        {
            string raw = GetRecord(record, BankAccountsColumn).Trim();
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (raw.Length == 0)
                return list;
            if (raw.StartsWith('['))
            {
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in doc.RootElement.EnumerateArray())
                        {
                            string name = el.ValueKind == JsonValueKind.String
                                ? (el.GetString() ?? "").Trim()
                                : el.ValueKind == JsonValueKind.Object &&
                                  el.TryGetProperty("Name", out var named)
                                    ? (named.GetString() ?? "").Trim()
                                    : "";
                            if (name.Length == 0 || !seen.Add(name))
                                continue;
                            list.Add(name);
                        }

                        return list;
                    }
                }
                catch
                {
                    // Corrupt JSON: treat the cell as a single typed name below.
                }
            }

            foreach (var part in raw.Split(new[] { '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = part.Trim();
                if (name.Length == 0 || !seen.Add(name))
                    continue;
                list.Add(name);
            }

            return list;
        }

        /// <summary>JSON for Bank Accounts, or blank when the party has no names on file.</summary>
        public static string FormatPartyBankAccounts(IEnumerable<string> names)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in names ?? Array.Empty<string>())
            {
                string name = (raw ?? "").Trim();
                if (name.Length == 0 || !seen.Add(name))
                    continue;
                list.Add(name);
            }

            return list.Count == 0 ? "" : JsonSerializer.Serialize(list);
        }

        /// <summary>One extra charge on a sales order or purchase: name, amount, and per pound or flat.</summary>
        public readonly record struct OtherCharge(string Name, string Amount, string Kind);

        /// <summary>Other charges stored as JSON, or one legacy Other / LB per-pound row.</summary>
        public static List<OtherCharge> OtherCharges(Dictionary<string, string> record)
        {
            var list = ParseOtherCharges(GetRecord(record, OtherChargesColumn));
            if (list.Count > 0)
                return list;
            string legacy = GetRecord(record, "Other / LB");
            if (!MoneyFormat.TryParse(legacy, out decimal amount) || amount == 0)
                return list;
            list.Add(new OtherCharge("Other", MoneyFormat.Store(amount), OtherChargePerPound));
            return list;
        }

        /// <summary>JSON for Other charges, or blank when the list is empty.</summary>
        public static string FormatOtherCharges(IEnumerable<OtherCharge> charges)
        {
            var list = new List<OtherCharge>();
            foreach (var item in charges ?? Array.Empty<OtherCharge>())
            {
                if (!MoneyFormat.TryParse(item.Amount, out decimal amount) || amount == 0)
                    continue;
                list.Add(new OtherCharge(
                    (item.Name ?? "").Trim(),
                    MoneyFormat.Store(amount),
                    NormalizeOtherChargeKind(item.Kind)));
            }

            return list.Count == 0 ? "" : JsonSerializer.Serialize(list);
        }

        /// <summary>Readable Other list for details and Review (Handling $0.10 / lb; Pallet $50.00 flat).</summary>
        public static string OtherChargesDisplay(Dictionary<string, string> record)
        {
            var list = OtherCharges(record);
            if (list.Count == 0)
                return "";
            return string.Join("; ", list.Select(OtherChargeLabel));
        }

        /// <summary>Sum of per-pound Other charges, used as the shared Other / LB on every product line.</summary>
        public static decimal OtherChargesPerPound(IEnumerable<OtherCharge> charges)
        {
            decimal total = 0;
            foreach (var item in charges ?? Array.Empty<OtherCharge>())
            {
                if (!IsOtherChargePerPound(item.Kind))
                    continue;
                if (MoneyFormat.TryParse(item.Amount, out decimal amount))
                    total += amount;
            }

            return total;
        }

        /// <summary>Sum of flat Other charges, added once to the order total.</summary>
        public static decimal OtherChargesFlat(IEnumerable<OtherCharge> charges)
        {
            decimal total = 0;
            foreach (var item in charges ?? Array.Empty<OtherCharge>())
            {
                if (IsOtherChargePerPound(item.Kind))
                    continue;
                if (MoneyFormat.TryParse(item.Amount, out decimal amount))
                    total += amount;
            }

            return total;
        }

        /// <summary>True when this extra is a per-pound rate (default).</summary>
        public static bool IsOtherChargePerPound(string? kind) =>
            NormalizeOtherChargeKind(kind) == OtherChargePerPound;

        /// <summary>Per pound or Flat rate; anything else is treated as per pound.</summary>
        public static string NormalizeOtherChargeKind(string? kind)
        {
            string text = (kind ?? "").Trim();
            if (text.Contains("flat", StringComparison.OrdinalIgnoreCase))
                return OtherChargeFlat;
            return OtherChargePerPound;
        }

        private static List<OtherCharge> ParseOtherCharges(string? raw)
        {
            var list = new List<OtherCharge>();
            raw = (raw ?? "").Trim();
            if (raw.Length == 0)
                return list;
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                    return list;
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object)
                        continue;
                    string name = JsonText(el, "Name");
                    string amount = JsonText(el, "Amount");
                    string kind = NormalizeOtherChargeKind(JsonText(el, "Kind"));
                    if (!MoneyFormat.TryParse(amount, out decimal parsed) || parsed == 0)
                        continue;
                    list.Add(new OtherCharge(name, MoneyFormat.Store(parsed), kind));
                }
            }
            catch
            {
                // Corrupt JSON is treated as no extras; legacy Other / LB still applies.
            }

            return list;
        }

        private static string JsonText(JsonElement el, string name)
        {
            if (!el.TryGetProperty(name, out var prop))
                return "";
            return prop.ValueKind == JsonValueKind.String ? prop.GetString() ?? "" : prop.ToString();
        }

        private static string OtherChargeLabel(OtherCharge item)
        {
            string name = item.Name.Trim();
            if (name.Length == 0)
                name = "Other";
            string price = MoneyFormat.Display(item.Amount);
            return IsOtherChargePerPound(item.Kind)
                ? name + " " + price + " / lb"
                : name + " " + price + " flat";
        }

        /// <summary>Comma-separated account names for the customer/vendor history view.</summary>
        public static string PartyBankAccountDisplay(Dictionary<string, string> record)
        {
            var names = PartyBankAccounts(record);
            return names.Count == 0 ? "" : string.Join(", ", names);
        }

        /// <summary>Bank account names stored on the invoice's customer (issued) or vendor (received).</summary>
        public static List<string> PartyBankAccountsForInvoice(Dictionary<string, string> invoice)
        {
            var party = PartyRecordForInvoice(invoice);
            return party == null ? new List<string>() : PartyBankAccounts(party);
        }

        /// <summary>
        /// True when this statement's Account or memo contains one of the party's stored
        /// bank-account names (the names as they appear on statements).
        /// </summary>
        public static bool BankLineMatchesPartyAccounts(
            Dictionary<string, string> row,
            IReadOnlyList<string> names)
        {
            if (names == null || names.Count == 0)
                return false;

            string account = GetRecord(row, "Account").Trim();
            string memo = GetRecordAny(row, "Description", "Notes", "Reference").Trim();
            foreach (var raw in names)
            {
                string name = (raw ?? "").Trim();
                // One-character names would match almost every memo.
                if (name.Length < 2)
                    continue;
                if (account.Length > 0 &&
                    (account.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                     account.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0))
                    return true;
                if (memo.Length > 0 &&
                    memo.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        /// <summary>Name plus address lines for the customer history view.</summary>
        public static string CustomerWarehouseDisplay(Dictionary<string, string> record)
        {
            var warehouses = CustomerWarehouses(record);
            if (warehouses.Count == 0)
                return "";
            return string.Join("\n\n", warehouses.Select(item =>
                item.Name.Length > 0 ? item.Name + "\n" + item.Address : item.Address));
        }

        /// <summary>Next unused C-n customer code.</summary>
        public static string NextCustomerCode()
        {
            int max = 1000;
            foreach (var record in ReadAllRecords(Customers))
            {
                string code = GetRecord(record, "Code").Trim();
                if (code.Length > 2 &&
                    code.StartsWith("C-", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(code[2..], out int number))
                    max = Math.Max(max, number);
            }

            return "C-" + (max + 1);
        }

        /// <summary>Next unused V-n vendor code.</summary>
        public static string NextVendorCode()
        {
            int max = 1000;
            foreach (var record in ReadAllRecords(Vendors))
            {
                string code = GetRecord(record, "Code").Trim();
                if (code.Length > 2 &&
                    code.StartsWith("V-", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(code[2..], out int number))
                    max = Math.Max(max, number);
            }

            return "V-" + (max + 1);
        }

        /// <summary>Keep only digit characters, used for routing and account numbers.</summary>
        public static string DigitsOnly(string? text)
        {
            // Input is null or empty: Where(char.IsDigit) would throw on null.
            if (string.IsNullOrEmpty(text))
                return "";
            var chars = text.Where(char.IsDigit).ToArray();
            return new string(chars);
        }

        /// <summary>Show only the last four account digits; short numbers stay unmasked.</summary>
        public static string MaskAccountNumber(string? raw)
        {
            string digits = DigitsOnly(raw);
            // No digits in the account number: masking nothing would show "•••• " junk.
            if (digits.Length == 0)
                return "";
            // Number is four digits or fewer: a last-four mask would hide the whole number.
            if (digits.Length <= 4)
                return digits;
            return "•••• " + digits[^4..];
        }

        /// <summary>Keep the stored account number when the user retyped only the mask or last four digits.</summary>
        public static string ResolveAccountNumber(string typed, string stored)
        {
            string typedDigits = DigitsOnly(typed);
            string storedDigits = DigitsOnly(stored);
            // User cleared the field: treat as a blank account, not "keep stored".
            if (typedDigits.Length == 0)
                return "";
            // Stored number is longer than four digits and the user retyped only the last four or the mask: keep the real account instead of saving the mask.
            if (storedDigits.Length > 4 &&
                (typedDigits == storedDigits[^4..] ||
                 typed.Trim() == MaskAccountNumber(storedDigits)))
                return storedDigits;
            return typedDigits;
        }

        /// <summary>Row workflow state. Blank (older rows) counts as Live.</summary>
        public static string StatusOf(Dictionary<string, string> record)
        {
            string value = GetRecord(record, RecordStatus).Trim();
            return value.Length == 0 ? RecordLive : value;
        }

        /// <summary>True when the row is queued as a new record awaiting review.</summary>
        public static bool IsWaitingAdd(Dictionary<string, string> record) =>
            StatusOf(record).Equals(RecordWaitingAdd, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the row is hidden pending administrator delete review.</summary>
        public static bool IsWaitingDelete(Dictionary<string, string> record) =>
            StatusOf(record).Equals(RecordWaitingDelete, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the row is waiting for add, edit, or delete confirmation.</summary>
        public static bool IsWaiting(Dictionary<string, string> record)
        {
            string status = StatusOf(record);
            return status.Equals(RecordWaitingAdd, StringComparison.OrdinalIgnoreCase) ||
                   status.Equals(RecordWaitingEdit, StringComparison.OrdinalIgnoreCase) ||
                   status.Equals(RecordWaitingDelete, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Parse a money or quantity cell ($1,234.50), (50), or blank → 0.</summary>
        public static decimal ParseMoney(string? text)
        {
            text = (text ?? "").Trim();
            // Money cell is blank: blank means 0, not a parse error.
            if (text.Length == 0)
                return 0;

            bool negative = text.StartsWith('(') && text.EndsWith(')');
            text = text.Replace("$", "").Replace(",", "").Replace("(", "").Replace(")", "").Trim();
            // Invariant first (CSV), then the PC's culture for typed values.
            // Text isn't a number in either culture: garbage cells must not throw; treat as 0.
            if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) &&
                !decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out amount))
                return 0;

            return negative ? -Math.Abs(amount) : amount;
        }

        /// <summary>
        /// Home-screen totals from sales and invoices in the current database view
        /// (live only, or archive + live when Old is on).
        /// </summary>
        public static DashboardSummary GetDashboardSummary()
        {
            decimal revenue = 0;
            decimal outstanding = 0;
            decimal late = 0;
            int overdue = 0;
            var deals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // User can read sales: Home revenue and deal count come from live sale amounts.
            if (TableAccess.Can(TableAccess.Sales))
            {
                foreach (var sale in ReadRecords(Sales))
                {
                    // Queued adds are not live revenue yet.
                    if (IsWaitingAdd(sale))
                        continue;
                    revenue += ParseMoney(GetRecord(sale, "Amount"));
                    string po = SalePo(sale);
                    string so = GetRecord(sale, "SO #").Trim();
                    // Deal identity: customer PO when present, otherwise SO #.
                    string key = po.Length > 0 ? po : so;
                    // Sale has a PO or SO: use that as the deal identity so multi-line lots count once.
                    if (key.Length > 0)
                        deals.Add(key);
                    // No PO/SO on this sale: still count the row via a unique placeholder so blank lots aren't dropped.
                    else
                        deals.Add("row:" + deals.Count);
                }
            }
            else if (TableAccess.Can(TableAccess.Invoices))
            {
                // Users without sales still see issued-invoice totals on Home.
                foreach (var invoice in ReadRecords(Invoices))
                {
                    // Queued add or vendor (received) invoice: those are not customer revenue.
                    if (IsWaitingAdd(invoice) || IsReceivedInvoice(invoice))
                        continue;
                    revenue += ParseMoney(GetRecord(invoice, "Amount"));
                }
            }

            // User can read invoices: outstanding and late cards need issued open invoices.
            if (TableAccess.Can(TableAccess.Invoices))
            {
                foreach (var invoice in ReadRecords(Invoices))
                {
                    // Queued, vendor, or closed invoice: outstanding would include bills, waiting rows, and paid invoices.
                    if (IsWaitingAdd(invoice) || IsReceivedInvoice(invoice) || InvoiceIsClosed(invoice))
                        continue;

                    decimal due = InvoiceOutstanding(invoice);
                    // Nothing left to collect: do not add to outstanding or count as overdue.
                    if (due <= 0)
                        continue;

                    outstanding += due;
                    // Due date is before today: split late vs current outstanding and increment overdue count.
                    if (InvoiceIsPastDue(invoice))
                    {
                        late += due;
                        overdue++;
                    }
                }
            }

            int dealCount = TableAccess.Can(TableAccess.Sales) ? deals.Count : 0;
            // Invoice-only users get a deal count from issued invoices instead of sales lots.
            if (dealCount == 0 && TableAccess.Can(TableAccess.Invoices) && !TableAccess.Can(TableAccess.Sales))
            {
                foreach (var invoice in ReadRecords(Invoices))
                {
                    // Queued or vendor invoice: deal count should only count issued customer invoices.
                    if (IsWaitingAdd(invoice) || IsReceivedInvoice(invoice))
                        continue;
                    string so = GetRecord(invoice, "SO #").Trim();
                    string number = GetRecord(invoice, "Invoice #").Trim();
                    // Deal identity for invoice-only users: SO # when present, otherwise Invoice #.
                    string key = so.Length > 0 ? so : number;
                    // Invoice has an SO or invoice number: skip blanks so HashSet is not one empty-string deal.
                    if (key.Length > 0)
                        deals.Add(key);
                }

                dealCount = deals.Count;
            }

            return new DashboardSummary(
                revenue,
                outstanding,
                late,
                dealCount,
                overdue,
                AppState.ViewingOldInventory);
        }

        /// <summary>Amount still due: the Outstanding cell, or Amount minus Paid when that cell is blank.</summary>
        internal static decimal InvoiceOutstanding(Dictionary<string, string> invoice)
        {
            decimal outstanding = ParseMoney(GetRecord(invoice, "Outstanding"));
            // Outstanding cell already has a positive amount: trust it; Amount minus Paid is only a fallback.
            if (outstanding > 0)
                return outstanding;

            decimal amount = ParseMoney(GetRecord(invoice, "Amount"));
            decimal paid = ParseMoney(GetRecord(invoice, "Paid"));
            return Math.Max(0, amount - paid);
        }

        /// <summary>True for vendor (received) invoices; older rows with a vendor and no customer count as received.</summary>
        internal static bool IsReceivedInvoice(Dictionary<string, string> invoice)
        {
            string type = GetRecord(invoice, InvoiceTypeColumn).Trim();
            // Type column is Received: vendor invoices must not be treated as issued customer invoices.
            if (type.Equals(InvoiceTypeReceived, StringComparison.OrdinalIgnoreCase))
                return true;
            // Type is Issued: stop the vendor/customer heuristic from flipping a labeled issued invoice.
            if (type.Equals(InvoiceTypeIssued, StringComparison.OrdinalIgnoreCase))
                return false;
            return GetRecord(invoice, "Vendor").Trim().Length > 0 &&
                   GetRecord(invoice, "Customer").Trim().Length == 0;
        }

        /// <summary>
        /// Party key for bulk invoice select: customer or vendor code when present,
        /// otherwise the name on the invoice row.
        /// </summary>
        internal static string InvoiceCompanyKey(Dictionary<string, string> invoice)
        {
            if (IsReceivedInvoice(invoice))
            {
                string code = GetRecordAny(invoice, "Vendor Code", "Vend ID").Trim();
                if (code.Length > 0)
                    return "V:" + code;
                return "V:" + GetRecordAny(invoice, "Vendor", "Vendor Name").Trim();
            }

            string customerCode = GetRecordAny(invoice, "Customer Code", "Cust ID").Trim();
            if (customerCode.Length > 0)
                return "C:" + customerCode;
            return "C:" + GetRecordAny(invoice, "Customer", "Customer Name").Trim();
        }

        /// <summary>True when both invoices belong to the same customer or the same vendor.</summary>
        internal static bool InvoiceSameCompany(
            Dictionary<string, string> left,
            Dictionary<string, string> right)
        {
            string a = InvoiceCompanyKey(left);
            string b = InvoiceCompanyKey(right);
            return a.Length > 2 && a.Equals(b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when this issued invoice belongs to the customer master row.</summary>
        internal static bool InvoiceMatchesCustomer(
            Dictionary<string, string> invoice,
            Dictionary<string, string> customer)
        {
            if (IsReceivedInvoice(invoice))
                return false;
            string customerCode = GetRecord(customer, "Code").Trim();
            string invoiceCode = GetRecordAny(invoice, "Customer Code", "Cust ID").Trim();
            if (customerCode.Length > 0 && invoiceCode.Length > 0)
                return customerCode.Equals(invoiceCode, StringComparison.OrdinalIgnoreCase);
            string invoiceName = GetRecordAny(invoice, "Customer", "Customer Name").Trim();
            return PartyNameEquals(customer, invoiceName);
        }

        /// <summary>Letterhead block: business name (or Cast Right Catch Co.), address, and phone.</summary>
        public static string CompanyAddressBlock()
        {
            var lines = new List<string>();
            string name = (AppState.BusinessName ?? "").Trim();
            // BusinessName is blank: letterhead would print an empty first line.
            if (name.Length == 0)
                name = "Cast Right Catch Co.";
            lines.Add(name);
            string address = (AppState.Address ?? "").Trim();
            // Address is set: skip adding a blank line to the letterhead block.
            if (address.Length > 0)
                lines.Add(address);
            string phone = (AppState.Phone ?? "").Trim();
            // Phone is set: skip adding a blank phone line.
            if (phone.Length > 0)
                lines.Add(phone);
            return string.Join(Environment.NewLine, lines);
        }

        /// <summary>
        /// Stamp Status to Sent after Outlook actually sends the invoice PDF.
        /// Paid and other closed statuses stay; this write is live (same as payment stamps).
        /// </summary>
        internal static void MarkInvoiceSent(string? invoiceNumber)
        {
            string number = (invoiceNumber ?? "").Trim();
            if (number.Length == 0 || !HasStore())
                return;

            UpdateRecords(
                Invoices,
                row => GetRecord(row, "Invoice #").Trim()
                    .Equals(number, StringComparison.OrdinalIgnoreCase),
                row =>
                {
                    string status = GetRecord(row, "Status").Trim();
                    if (status.Equals("Paid", StringComparison.OrdinalIgnoreCase) ||
                        status.Equals("Sent", StringComparison.OrdinalIgnoreCase) ||
                        InvoiceIsClosed(row))
                        return;
                    row["Status"] = "Sent";
                });
        }

        /// <summary>True when status is paid/closed/complete/settled, or outstanding is zero on a billed invoice.</summary>
        internal static bool InvoiceIsClosed(Dictionary<string, string> invoice)
        {
            string status = GetRecord(invoice, "Status").Trim();
            // Status is a closed-state word: these invoices must not appear in outstanding even if the Outstanding cell is stale.
            if (status.Equals("paid", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("closed", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("complete", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("completed", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("settled", StringComparison.OrdinalIgnoreCase))
                return true;

            return InvoiceOutstanding(invoice) <= 0 && ParseMoney(GetRecord(invoice, "Amount")) > 0;
        }

        /// <summary>True when remaining is due: the row chip is gold. Right-click still uses CanMatchInvoicePayment after it is paid.</summary>
        public static bool CanReceiveInvoicePayment(Dictionary<string, string> invoice)
        {
            if (!CanMatchInvoicePayment(invoice))
                return false;
            return InvoiceOutstanding(invoice) > 0;
        }

        /// <summary>True when the user may tag bank lines onto this invoice (even if it is already paid).</summary>
        public static bool CanMatchInvoicePayment(Dictionary<string, string> invoice)
        {
            if (!HasStore())
                return false;
            // Queued adds are not live invoices yet; matching would tag a number that is not on the table.
            if (IsWaitingAdd(invoice))
                return false;
            if (!TableAccess.Can(TableAccess.Invoices) || !TableAccess.Can(TableAccess.Banking))
                return false;
            return DataAccess.CanMutate(Invoices) && DataAccess.CanMutate(BankTransactions);
        }

        /// <summary>
        /// Bank lines that can be matched to this invoice: already allocated to it, leftover
        /// from the same customer or vendor, or untagged deposits (issued) / withdrawals (received).
        /// Leftover from a different party stays out.
        /// </summary>
        public static List<Dictionary<string, string>> BankLinesForPayment(
            Dictionary<string, string> invoice)
        {
            BankFeed.EnsureSchema();
            string number = GetRecord(invoice, "Invoice #").Trim();
            bool received = IsReceivedInvoice(invoice);
            string partyCode = PartyCodeFromInvoice(invoice, received);
            string partyName = received
                ? GetRecord(invoice, "Vendor")
                : GetRecordAny(invoice, "Customer", "Customer Name");
            var list = new List<Dictionary<string, string>>();
            foreach (var row in ReadRecords(BankTransactions))
            {
                // Queued adds are not live statement lines yet.
                if (IsWaitingAdd(row))
                    continue;
                decimal amount = ParseMoney(GetRecord(row, "Amount"));
                // Issued invoices collect deposits; received invoices are paid with withdrawals.
                if (received ? amount >= 0 : amount <= 0)
                    continue;

                decimal here = BankFeed.AllocatedTo(row, number);
                decimal available = BankFeed.AvailableFor(row, number);
                // Already on this invoice: keep it so the matcher can unmatch.
                if (here > 0)
                {
                    BankFeed.SetAppliedHere(row, here);
                    list.Add(row);
                    continue;
                }

                // Fully allocated to other invoices: nothing left to apply here.
                if (available <= 0)
                    continue;
                if (!PaymentBelongsToParty(row, received, partyCode, partyName))
                    continue;
                list.Add(row);
            }

            return list;
        }

        /// <summary>
        /// Untagged lines are open to any party. Once a customer or vendor is stamped,
        /// leftover can only be applied to that party's invoices.
        /// </summary>
        private static bool PaymentBelongsToParty(
            Dictionary<string, string> row,
            bool vendor,
            string partyCode,
            string partyName)
        {
            string rowCode = vendor
                ? GetRecord(row, "Vendor Code").Trim()
                : GetRecord(row, "Customer Code").Trim();
            // No party on the line yet: first match assigns it.
            if (rowCode.Length == 0)
                return true;
            if (partyCode.Length > 0 &&
                rowCode.Equals(partyCode, StringComparison.OrdinalIgnoreCase))
                return true;
            return vendor
                ? MatchesVendor(row, partyCode, partyName)
                : MatchesCustomer(row, partyCode, partyName);
        }

        /// <summary>
        /// Allocate matched bank lines onto this invoice (only the amount still due),
        /// keep leftover on the same customer or vendor, and write Paid / Outstanding / Status.
        /// Live write so the balance updates immediately (invoice field edits still go to Review).
        /// </summary>
        public static MutateResult ApplyInvoicePayment(
            Dictionary<string, string> invoice,
            IReadOnlyList<Dictionary<string, string>> matched)
        {
            if (!CanMatchInvoicePayment(invoice))
                return MutateResult.Deny("You cannot match a payment on that invoice.");

            string number = GetRecord(invoice, "Invoice #").Trim();
            // Invoice # is the identity for tagging bank lines; blank would match every untagged row.
            if (number.Length == 0)
                return MutateResult.Deny("This invoice has no invoice number.");

            decimal amount = ParseMoney(GetRecord(invoice, "Amount"));
            var keep = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            decimal paid = 0;
            foreach (var row in matched)
            {
                string key = BankFeed.RowIdentity(row);
                // Duplicate identity in the matched list: count the payment once.
                if (keep.ContainsKey(key))
                    continue;
                decimal free = BankFeed.AvailableFor(row, number);
                decimal want = BankFeed.AppliedHere(row);
                if (want <= 0)
                    want = free;
                decimal use = Math.Min(free, Math.Min(want, Math.Max(0m, amount - paid)));
                // Nothing left on the invoice or on this line: skip so leftover stays for other invoices.
                if (use <= 0)
                    continue;
                keep[key] = use;
                paid += use;
            }

            bool received = IsReceivedInvoice(invoice);
            string customerCode = PartyCodeFromInvoice(invoice, vendor: false);
            string vendorCode = PartyCodeFromInvoice(invoice, vendor: true);
            string so = GetRecord(invoice, "SO #").Trim();
            string po = GetRecord(invoice, "PO #").Trim();

            UpdateRecords(
                BankTransactions,
                row =>
                {
                    string key = BankFeed.RowIdentity(row);
                    return keep.ContainsKey(key) || BankFeed.AllocatedTo(row, number) > 0;
                },
                row =>
                {
                    string key = BankFeed.RowIdentity(row);
                    decimal use = keep.TryGetValue(key, out var applied) ? applied : 0m;
                    BankFeed.SetAllocation(row, number, use);
                    // Fully unmatched: drop the party stamp so the line can be applied to a different customer.
                    if (BankFeed.InvoiceNumbers(row).Count == 0)
                        ClearPaymentParty(row);
                    // Matched or leftover still belongs to this party so it cannot be spent on someone else.
                    else if (use > 0 || BankFeed.Unapplied(row) > 0)
                    {
                        if (received)
                        {
                            if (vendorCode.Length > 0)
                                row["Vendor Code"] = vendorCode;
                            if (po.Length > 0)
                                row["PO #"] = po;
                        }
                        else
                        {
                            if (customerCode.Length > 0)
                                row["Customer Code"] = customerCode;
                            if (so.Length > 0)
                                row["SO #"] = so;
                        }
                    }
                });

            WriteInvoicePaymentFromBank(number);
            return MutateResult.Saved();
        }

        /// <summary>Write Category on one bank line. Blank becomes Not categorized.</summary>
        public static MutateResult SetBankCategory(Dictionary<string, string> row, string? category)
        {
            BankFeed.EnsureSchema();
            if (!DataAccess.CanMutate(BankTransactions))
                return MutateResult.Deny("This account can only view that table.");

            string value = BankCategories.Display(category);
            string id = BankFeed.RowIdentity(row);
            if (id.Length == 0)
                return MutateResult.Deny("That statement could not be updated.");

            int updated = UpdateRecords(
                BankTransactions,
                candidate => BankFeed.RowIdentity(candidate).Equals(id, StringComparison.OrdinalIgnoreCase),
                candidate => candidate[BankFeed.CategoryColumn] = value);
            if (updated == 0)
                return MutateResult.Deny("That statement could not be updated.");
            return MutateResult.Saved();
        }

        /// <summary>Rewrite stored Category after an Admin rename so old names do not linger.</summary>
        public static void RenameBankCategory(string oldName, string newName)
        {
            string from = (oldName ?? "").Trim();
            string to = BankCategories.Display(newName);
            if (from.Length == 0 || from.Equals(to, StringComparison.OrdinalIgnoreCase))
                return;
            BankFeed.EnsureSchema();
            UpdateRecords(
                BankTransactions,
                row => GetRecord(row, BankFeed.CategoryColumn).Equals(from, StringComparison.OrdinalIgnoreCase),
                row => row[BankFeed.CategoryColumn] = to);
        }

        /// <summary>Deleted catalog name: those lines become Not categorized and return to the top of Banking.</summary>
        public static void ClearBankCategory(string name)
        {
            string from = (name ?? "").Trim();
            if (from.Length == 0 || BankCategories.IsBuiltIn(from))
                return;
            BankFeed.EnsureSchema();
            UpdateRecords(
                BankTransactions,
                row => GetRecord(row, BankFeed.CategoryColumn).Equals(from, StringComparison.OrdinalIgnoreCase),
                row => row[BankFeed.CategoryColumn] = BankCategories.Uncategorized);
        }

        /// <summary>
        /// Remove this invoice's share from one statement line and rewrite Paid / Outstanding
        /// from whatever is still allocated. A line with no invoices left is untagged so it
        /// can be matched to a different customer.
        /// </summary>
        public static MutateResult UnmatchInvoicePayment(
            Dictionary<string, string> invoice,
            Dictionary<string, string> bankRow)
        {
            if (!CanMatchInvoicePayment(invoice))
                return MutateResult.Deny("You cannot unmatch a payment on that invoice.");

            string number = GetRecord(invoice, "Invoice #").Trim();
            // Invoice # is the allocation key; blank would not identify a share to remove.
            if (number.Length == 0)
                return MutateResult.Deny("This invoice has no invoice number.");
            if (BankFeed.AllocatedTo(bankRow, number) <= 0)
                return MutateResult.Deny("That statement is not matched to this invoice.");

            string identity = BankFeed.RowIdentity(bankRow);
            int updated = UpdateRecords(
                BankTransactions,
                row => BankFeed.RowIdentity(row).Equals(identity, StringComparison.OrdinalIgnoreCase),
                row =>
                {
                    BankFeed.SetAllocation(row, number, 0);
                    // No remaining invoices: release the party so leftover is not locked to the wrong customer.
                    if (BankFeed.InvoiceNumbers(row).Count == 0)
                        ClearPaymentParty(row);
                });
            // Identity did not hit a live bank row (deleted, or a placeholder).
            if (updated == 0)
                return MutateResult.Deny("That statement could not be updated.");

            WriteInvoicePaymentFromBank(number);
            return MutateResult.Saved();
        }

        /// <summary>True when this bank line is allocated to at least one invoice and the user may unmatch.</summary>
        public static bool CanUnmatchBankLine(Dictionary<string, string> row)
        {
            if (!HasStore() || IsWaitingAdd(row))
                return false;
            if (BankFeed.InvoiceNumbers(row).Count == 0)
                return false;
            if (!TableAccess.Can(TableAccess.Invoices) || !TableAccess.Can(TableAccess.Banking))
                return false;
            return DataAccess.CanMutate(Invoices) && DataAccess.CanMutate(BankTransactions);
        }

        /// <summary>Drop customer/vendor tags so an unmatched line is open for any party again.</summary>
        private static void ClearPaymentParty(Dictionary<string, string> row)
        {
            row["Customer Code"] = "";
            row["Vendor Code"] = "";
            row["SO #"] = "";
            row["PO #"] = "";
        }

        /// <summary>
        /// Take this invoice off every bank line. Leftover stays on that customer or vendor
        /// so the payment can go on their other invoices. Does not rewrite the invoice row.
        /// </summary>
        private static void ReleaseInvoicePayments(string? invoiceNumber)
        {
            string number = (invoiceNumber ?? "").Trim();
            // Blank number would match nothing useful and must not rewrite every bank line.
            if (number.Length == 0 || !HasStore())
                return;

            UpdateRecords(
                BankTransactions,
                row => !IsWaitingAdd(row) && BankFeed.AllocatedTo(row, number) > 0,
                row => BankFeed.SetAllocation(row, number, 0));
        }

        /// <summary>Rewrite invoice Paid / Outstanding / Status from remaining bank allocations.</summary>
        private static void WriteInvoicePaymentFromBank(string invoiceNumber)
        {
            string number = (invoiceNumber ?? "").Trim();
            // Blank number would match every invoice; skip rather than rewrite the whole table.
            if (number.Length == 0)
                return;

            var invoice = FindInvoice(number);
            // Invoice was deleted between match and unmatch: bank line is already updated.
            if (invoice == null)
                return;

            decimal amount = ParseMoney(GetRecord(invoice, "Amount"));
            decimal paid = 0;
            string method = "";
            foreach (var row in ReadRecords(BankTransactions))
            {
                if (IsWaitingAdd(row))
                    continue;
                decimal here = BankFeed.AllocatedTo(row, number);
                if (here <= 0)
                    continue;
                paid += here;
                if (method.Length == 0)
                    method = GetRecordAny(row, "Method", "Type").Trim();
            }

            decimal remaining = Math.Max(0m, amount - paid);
            string status = remaining <= 0 && amount > 0
                ? "Paid"
                : GetRecord(invoice, "Status").Trim();
            // Fully paid invoices that still said Open/blank become Paid; a leftover balance that still said Paid goes back to Open.
            if (remaining > 0 &&
                (status.Equals("Paid", StringComparison.OrdinalIgnoreCase) ||
                 status.Equals("paid", StringComparison.OrdinalIgnoreCase)))
                status = "Open";
            if (status.Length == 0)
                status = remaining <= 0 ? "Paid" : "Open";

            UpdateRecords(
                Invoices,
                row => GetRecord(row, "Invoice #").Trim()
                    .Equals(number, StringComparison.OrdinalIgnoreCase),
                row =>
                {
                    row["Paid"] = MoneyFormat.Plain(paid);
                    row["Outstanding"] = MoneyFormat.Plain(remaining);
                    row["Status"] = status;
                    // A payment is still on the invoice: stamp today's date so archive/process-complete can see it.
                    if (paid > 0)
                        row["Payment Date"] = CsvIO.Date(DateTime.Today);
                    else
                        row["Payment Date"] = "";
                    row["Payment Method"] = method;
                });
        }

        /// <summary>First live invoice whose Invoice # matches, or null.</summary>
        public static Dictionary<string, string>? FindInvoice(string? number)
        {
            string key = (number ?? "").Trim();
            // Blank number cannot identify an invoice.
            if (key.Length == 0)
                return null;
            foreach (var record in ReadRecords(Invoices))
            {
                if (GetRecord(record, "Invoice #").Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                    return record;
            }

            return null;
        }

        /// <summary>
        /// Customer or vendor Code stored on the invoice, or looked up from the party name
        /// so bank lines still land on the history tab when the invoice omitted the code.
        /// </summary>
        private static string PartyCodeFromInvoice(Dictionary<string, string> invoice, bool vendor)
        {
            string code = vendor
                ? GetRecordAny(invoice, "Vendor Code")
                : GetRecordAny(invoice, "Customer Code", "Cust ID");
            if (code.Length > 0)
                return code.Trim();

            string name = vendor
                ? GetRecord(invoice, "Vendor")
                : GetRecordAny(invoice, "Customer", "Customer Name");
            // No name to match: the invoice cannot point at a customer or vendor row.
            if (name.Length == 0)
                return "";

            foreach (var party in ReadRecords(vendor ? Vendors : Customers))
            {
                if (PartyNameEquals(party, name))
                    return GetRecord(party, "Code").Trim();
            }

            return "";
        }

        /// <summary>Customer (issued) or vendor (received) master row for this invoice, or null.</summary>
        internal static Dictionary<string, string>? PartyRecordForInvoice(Dictionary<string, string> invoice)
        {
            bool vendor = IsReceivedInvoice(invoice);
            string code = PartyCodeFromInvoice(invoice, vendor);
            string name = vendor
                ? GetRecord(invoice, "Vendor")
                : GetRecordAny(invoice, "Customer", "Customer Name");
            // Invoice has no party identity: bank-account names cannot be looked up.
            if (code.Length == 0 && name.Length == 0)
                return null;

            Dictionary<string, string>? byName = null;
            foreach (var record in ReadRecords(vendor ? Vendors : Customers))
            {
                string recCode = GetRecord(record, "Code").Trim();
                // Codes are unique; a code hit is the party even when names differ.
                if (code.Length > 0 && recCode.Equals(code, StringComparison.OrdinalIgnoreCase))
                    return record;
                if (byName == null &&
                    (vendor ? MatchesVendor(record, code, name) : MatchesCustomer(record, code, name)))
                    byName = record;
            }

            return byName;
        }

        /// <summary>Days to pay from a Terms / Payment Term value such as 21 or NET 21; null when none.</summary>
        public static int? TermDays(string? terms)
        {
            string text = (terms ?? "").Trim();
            // A stored calendar date is not a day count; first digits would be the month.
            if (text.IndexOfAny(new[] { '/', '-' }) >= 0 && DateTime.TryParse(text, out _))
                return null;
            var match = System.Text.RegularExpressions.Regex.Match(text, @"\d+");
            if (match.Success && int.TryParse(match.Value, out int days) && days >= 0)
                return days;
            return null;
        }

        /// <summary>Due date is start plus the days in Terms; missing terms default to 15 for invoices.</summary>
        public static DateTime DueDateFromTerms(DateTime start, string? terms)
        {
            return start.Date.AddDays(TermDays(terms) ?? 15);
        }

        /// <summary>Sales due date: ship date plus Payment Term days, or the ship date when days are blank.</summary>
        public static DateTime DueDateFromShipAndTerms(DateTime ship, string? terms)
        {
            return ship.Date.AddDays(TermDays(terms) ?? 0);
        }

        /// <summary>True when Due Date parses and is before today; unparseable dates are not treated as late.</summary>
        internal static bool InvoiceIsPastDue(Dictionary<string, string> invoice)
        {
            string dueText = GetRecord(invoice, "Due Date").Trim();
            // Due Date is not a date: unparseable dates must not count as late.
            if (!DateTime.TryParse(dueText, out var due))
                return false;
            return due.Date < DateTime.Today;
        }

        /// <summary>First non-empty cell among the given columns, for party names that use several headers.</summary>
        public static string GetRecordAny(Dictionary<string, string> record, params string[] columns)
        {
            foreach (var column in columns)
            {
                string value = GetRecord(record, column).Trim();
                // This column has text: return the first non-empty so callers can pass several party-name headers.
                if (value.Length > 0)
                    return value;
            }

            return "";
        }

        /// <summary>Legal/company name on a customer or vendor row (stored in Name).</summary>
        public static string PartyCompanyName(Dictionary<string, string> record) =>
            GetRecord(record, "Name").Trim();

        /// <summary>Doing-business-as name on a customer or vendor row (stored in Company).</summary>
        public static string PartyDba(Dictionary<string, string> record) =>
            GetRecord(record, "Company").Trim();

        /// <summary>Invoice/SO/PO label: company DBA dba, or company alone when DBA is blank or the same.</summary>
        public static string PartyDocumentName(Dictionary<string, string> record)
        {
            string company = PartyCompanyName(record);
            string dba = PartyDba(record);
            // No company on the row: fall back to DBA so lookups still have a label.
            if (company.Length == 0)
                return dba;
            // Blank or duplicate DBA would print "Acme DBA Acme"; keep the company name only.
            if (dba.Length == 0 || dba.Equals(company, StringComparison.OrdinalIgnoreCase))
                return company;
            return company + " DBA " + dba;
        }

        /// <summary>True when two party labels are the same company, including company DBA dba vs company alone.</summary>
        public static bool PartyLabelMatches(string? a, string? b)
        {
            a = (a ?? "").Trim();
            b = (b ?? "").Trim();
            // Either side blank: there is no name to compare.
            if (a.Length == 0 || b.Length == 0)
                return false;
            if (a.Equals(b, StringComparison.OrdinalIgnoreCase))
                return true;
            // New documents store "Company DBA Dba"; older ones stored only the company name.
            if (a.StartsWith(b + " DBA ", StringComparison.OrdinalIgnoreCase))
                return true;
            if (b.StartsWith(a + " DBA ", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        /// <summary>True when <paramref name="name"/> is this party's company, DBA, or document label.</summary>
        public static bool PartyNameEquals(Dictionary<string, string> record, string? name)
        {
            name = (name ?? "").Trim();
            // Blank name cannot match a customer or vendor.
            if (name.Length == 0)
                return false;
            return PartyLabelMatches(PartyDocumentName(record), name) ||
                   PartyLabelMatches(PartyCompanyName(record), name) ||
                   PartyLabelMatches(PartyDba(record), name);
        }

        /// <summary>
        /// Money still owed this vendor: purchase lot Total Cost plus signed bank amounts
        /// (withdrawals are negative, so payments to the vendor reduce the balance).
        /// </summary>
        public static decimal VendorCurrentBalance(Dictionary<string, string> vendor) =>
            VendorCurrentBalance(
                GetRecord(vendor, "Code"),
                PartyCompanyName(vendor),
                PartyDba(vendor),
                vendor);

        /// <summary>Money still owed the vendor identified by code/company/DBA.</summary>
        public static decimal VendorCurrentBalance(
            string? code,
            string? name,
            string? company,
            Dictionary<string, string>? stored = null)
        {
            code = (code ?? "").Trim();
            name = (name ?? "").Trim();
            company = (company ?? "").Trim();
            // No inventory store: fall back to the value already on the vendor row.
            if (!HasStore())
                return StoredVendorBalance(stored);

            // Hidden purchase table: lots cannot be summed, so keep the stored balance.
            if (!TableAccess.Can(TableAccess.Purchases))
                return stored != null ? StoredVendorBalance(stored) : StoredVendorBalanceByCode(code);

            decimal lots = 0;
            foreach (var purchase in ReadRecords(PurchaseSales))
            {
                // Queued adds are not live payables yet.
                if (IsWaitingAdd(purchase))
                    continue;
                if (!MatchesVendor(purchase, code, name))
                    continue;
                lots += ParseMoney(GetRecord(purchase, "Total Cost"));
            }

            decimal bank = 0;
            // Hidden banking table: show lot cost only; payments are not visible to this user.
            if (TableAccess.Can(TableAccess.Banking))
            {
                foreach (var row in BankFeed.TransactionsForVendor(code, name, company))
                    bank += ParseMoney(GetRecord(row, "Amount"));
            }

            return lots + bank;
        }

        /// <summary>Current Balance per vendor Code from lots and bank statements.</summary>
        public static Dictionary<string, decimal> VendorCurrentBalances(
            List<Dictionary<string, string>> vendors)
        {
            var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            // Empty vendor list or no store: callers overlay nothing.
            if (vendors.Count == 0 || !HasStore())
                return map;

            // Hidden purchase table: keep whatever is already stored on each vendor row.
            if (!TableAccess.Can(TableAccess.Purchases))
            {
                foreach (var vendor in vendors)
                {
                    string code = GetRecord(vendor, "Code").Trim();
                    if (code.Length == 0)
                        continue;
                    map[code] = StoredVendorBalance(vendor);
                }

                return map;
            }

            foreach (var vendor in vendors)
            {
                string code = GetRecord(vendor, "Code").Trim();
                if (code.Length > 0)
                    map[code] = 0;
            }

            foreach (var purchase in ReadRecords(PurchaseSales))
            {
                // Queued adds are not live payables yet.
                if (IsWaitingAdd(purchase))
                    continue;
                foreach (var vendor in vendors)
                {
                    string code = GetRecord(vendor, "Code").Trim();
                    if (code.Length == 0 || !MatchesVendor(purchase, code, PartyCompanyName(vendor)))
                        continue;
                    map[code] = map[code] + ParseMoney(GetRecord(purchase, "Total Cost"));
                    break;
                }
            }

            // Hidden banking table: leave the lot totals as-is.
            if (!TableAccess.Can(TableAccess.Banking))
                return map;

            foreach (var vendor in vendors)
            {
                string code = GetRecord(vendor, "Code").Trim();
                if (code.Length == 0)
                    continue;
                decimal bank = 0;
                foreach (var row in BankFeed.TransactionsForVendor(
                             code,
                             PartyCompanyName(vendor),
                             PartyDba(vendor)))
                    bank += ParseMoney(GetRecord(row, "Amount"));
                map.TryGetValue(code, out decimal current);
                map[code] = current + bank;
            }

            return map;
        }

        /// <summary>Write Current Balance and legacy Amount from lots plus bank statements.</summary>
        public static void ApplyVendorCurrentBalance(
            Dictionary<string, string> fields,
            string code,
            string name,
            string company)
        {
            string stored = MoneyFormat.Plain(VendorCurrentBalance(code, name, company));
            fields["Current Balance"] = stored;
            fields["Amount"] = stored;
        }

        /// <summary>Stored Current Balance, or Amount when that cell was never filled.</summary>
        private static decimal StoredVendorBalance(Dictionary<string, string>? vendor)
        {
            // No vendor row to read: callers treat missing stored balance as 0.
            if (vendor == null)
                return 0;
            string current = GetRecord(vendor, "Current Balance").Trim();
            // Current Balance has a typed/computed value: prefer it over the older Amount column.
            if (current.Length > 0)
                return ParseMoney(current);
            return ParseMoney(GetRecord(vendor, "Amount"));
        }

        /// <summary>Look up the stored vendor balance by Code when the row was not passed in.</summary>
        private static decimal StoredVendorBalanceByCode(string code)
        {
            // Blank code cannot match a vendor row.
            if (code.Length == 0)
                return 0;
            foreach (var vendor in ReadRecords(Vendors))
            {
                if (!GetRecord(vendor, "Code").Equals(code, StringComparison.OrdinalIgnoreCase))
                    continue;
                return StoredVendorBalance(vendor);
            }

            return 0;
        }

        /// <summary>
        /// Money this customer still owes us: remaining amounts on open invoices we issued,
        /// minus leftover deposits still sitting on that customer.
        /// Received (vendor) invoices, queued adds, and paid/closed invoices are skipped.
        /// </summary>
        public static decimal CustomerCurrentBalance(Dictionary<string, string> customer) =>
            CustomerCurrentBalance(
                GetRecord(customer, "Code"),
                PartyCompanyName(customer),
                PartyDba(customer),
                customer);

        /// <summary>Money this customer still owes us, identified by code/company/DBA.</summary>
        public static decimal CustomerCurrentBalance(
            string? code,
            string? name,
            string? company,
            Dictionary<string, string>? stored = null)
        {
            code = (code ?? "").Trim();
            name = (name ?? "").Trim();
            company = (company ?? "").Trim();
            // No inventory store: fall back to the value already on the customer row.
            if (!HasStore())
                return StoredCustomerBalance(stored);

            // Hidden invoice table: open invoices cannot be summed, so keep the stored balance.
            if (!TableAccess.Can(TableAccess.Invoices))
                return stored != null ? StoredCustomerBalance(stored) : StoredCustomerBalanceByCode(code);

            decimal owed = 0;
            foreach (var invoice in ReadRecords(Invoices))
            {
                // Queued add, vendor bill, or paid invoice: those are not amounts the customer owes us.
                if (IsWaitingAdd(invoice) || IsReceivedInvoice(invoice) || InvoiceIsClosed(invoice))
                    continue;
                if (!MatchesCustomer(invoice, code, name) &&
                    (company.Length == 0 ||
                     company.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                     !MatchesCustomer(invoice, code, company)))
                    continue;
                decimal due = InvoiceOutstanding(invoice);
                // Nothing left on this invoice: skip so paid rows with a stale Outstanding cell do not add.
                if (due <= 0)
                    continue;
                owed += due;
            }

            return owed - UnappliedCustomerCredit(code, name, company);
        }

        /// <summary>Current Balance per customer Code from open issued invoices.</summary>
        public static Dictionary<string, decimal> CustomerCurrentBalances(
            List<Dictionary<string, string>> customers)
        {
            var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            // Empty customer list or no store: callers overlay nothing.
            if (customers.Count == 0 || !HasStore())
                return map;

            // Hidden invoice table: keep whatever is already stored on each customer row.
            if (!TableAccess.Can(TableAccess.Invoices))
            {
                foreach (var customer in customers)
                {
                    string code = GetRecord(customer, "Code").Trim();
                    if (code.Length == 0)
                        continue;
                    map[code] = StoredCustomerBalance(customer);
                }

                return map;
            }

            foreach (var customer in customers)
            {
                string code = GetRecord(customer, "Code").Trim();
                if (code.Length > 0)
                    map[code] = 0;
            }

            foreach (var invoice in ReadRecords(Invoices))
            {
                // Queued add, vendor bill, or paid invoice: those are not amounts the customer owes us.
                if (IsWaitingAdd(invoice) || IsReceivedInvoice(invoice) || InvoiceIsClosed(invoice))
                    continue;
                decimal due = InvoiceOutstanding(invoice);
                // Nothing left on this invoice: skip so paid rows with a stale Outstanding cell do not add.
                if (due <= 0)
                    continue;
                foreach (var customer in customers)
                {
                    string code = GetRecord(customer, "Code").Trim();
                    if (code.Length == 0 || !MatchesCustomer(invoice, code, PartyCompanyName(customer)))
                        continue;
                    map[code] = map[code] + due;
                    break;
                }
            }

            ApplyUnappliedCustomerCredits(map, customers);
            return map;
        }

        /// <summary>Leftover deposits tagged to this customer after invoices took their share.</summary>
        private static decimal UnappliedCustomerCredit(string code, string name, string company)
        {
            if (!TableAccess.Can(TableAccess.Banking))
                return 0;
            decimal credit = 0;
            foreach (var row in ReadRecords(BankTransactions))
            {
                if (IsWaitingAdd(row))
                    continue;
                // Withdrawals are vendor payments, not customer leftover.
                if (ParseMoney(GetRecord(row, "Amount")) <= 0)
                    continue;
                decimal left = BankFeed.Unapplied(row);
                if (left <= 0)
                    continue;
                if (!MatchesCustomer(row, code, name) &&
                    (company.Length == 0 ||
                     company.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                     !MatchesCustomer(row, code, company)))
                    continue;
                credit += left;
            }

            return credit;
        }

        /// <summary>Subtract leftover deposits from each customer's computed balance.</summary>
        private static void ApplyUnappliedCustomerCredits(
            Dictionary<string, decimal> map,
            List<Dictionary<string, string>> customers)
        {
            if (!TableAccess.Can(TableAccess.Banking) || map.Count == 0)
                return;
            foreach (var row in ReadRecords(BankTransactions))
            {
                if (IsWaitingAdd(row))
                    continue;
                if (ParseMoney(GetRecord(row, "Amount")) <= 0)
                    continue;
                decimal left = BankFeed.Unapplied(row);
                if (left <= 0)
                    continue;
                string rowCode = GetRecord(row, "Customer Code").Trim();
                if (rowCode.Length > 0 && map.ContainsKey(rowCode))
                {
                    map[rowCode] -= left;
                    continue;
                }

                foreach (var customer in customers)
                {
                    string code = GetRecord(customer, "Code").Trim();
                    if (code.Length == 0 || !map.ContainsKey(code))
                        continue;
                    if (!MatchesCustomer(row, code, PartyCompanyName(customer)))
                        continue;
                    map[code] -= left;
                    break;
                }
            }
        }

        /// <summary>Write Current Balance from open issued invoices. Credit Limit stays in Amount.</summary>
        public static void ApplyCustomerCurrentBalance(
            Dictionary<string, string> fields,
            string code,
            string name,
            string company)
        {
            fields["Current Balance"] = MoneyFormat.Plain(CustomerCurrentBalance(code, name, company));
        }

        /// <summary>Stored Current Balance on the customer row; Amount is Credit Limit and is ignored.</summary>
        private static decimal StoredCustomerBalance(Dictionary<string, string>? customer)
        {
            // No customer row to read: callers treat missing stored balance as 0.
            if (customer == null)
                return 0;
            return ParseMoney(GetRecord(customer, "Current Balance"));
        }

        /// <summary>Look up the stored customer balance by Code when the row was not passed in.</summary>
        private static decimal StoredCustomerBalanceByCode(string code)
        {
            // Blank code cannot match a customer row.
            if (code.Length == 0)
                return 0;
            foreach (var customer in ReadRecords(Customers))
            {
                if (!GetRecord(customer, "Code").Equals(code, StringComparison.OrdinalIgnoreCase))
                    continue;
                return StoredCustomerBalance(customer);
            }

            return 0;
        }

        /// <summary>Uppercase PO/SO key with whitespace removed so CRC26-10001 matches CRC26 - 10001.</summary>
        public static string NormalizePo(string? po)
        {
            // PO is null or blank: normalizing empty should be "" rather than throwing on null.
            if (string.IsNullOrWhiteSpace(po))
                return "";

            return new string(po.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        }

        /// <summary>Add item-catalog columns that older databases may not have yet.</summary>
        public static void EnsureItemColumns() =>
            EnsureFileColumns(ItemCodes, "Pack Size", ShelfLifeMonthsColumn, MinimumProfitColumn);

        /// <summary>Add purchase columns that older databases may not have yet.</summary>
        public static void EnsurePurchaseColumns() =>
            EnsureFileColumns(
                PurchaseSales,
                SaleByDateColumn,
                OverrideMinimumProfitColumn,
                FreightTermsColumn,
                OtherChargesColumn);

        /// <summary>Add sales columns that older databases may not have yet.</summary>
        public static void EnsureSalesColumns() =>
            EnsureFileColumns(
                Sales,
                FreightCompanyColumn,
                FreightTermsColumn,
                PaymentTermColumn,
                "Overhead / LB",
                "Freight / LB",
                "Other / LB",
                OtherChargesColumn);

        /// <summary>Stored item-codes column for product condition (Fresh, Frozen, PF).</summary>
        public const string ItemConditionColumn = "Fresh / Frozen";

        /// <summary>Fresh, Frozen, or PF. Maps older “Previously frozen” text to PF.</summary>
        public static string NormalizeItemCondition(string? value)
        {
            value = (value ?? "").Trim();
            if (value.Length == 0)
                return "";
            if (value.Equals("PF", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("PF ", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("Previously frozen", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("Previously frozen", StringComparison.OrdinalIgnoreCase))
                return "PF";
            if (value.Equals("Frozen", StringComparison.OrdinalIgnoreCase))
                return "Frozen";
            if (value.Equals("Fresh", StringComparison.OrdinalIgnoreCase))
                return "Fresh";
            return value;
        }

        /// <summary>True for Frozen and PF (previously frozen); Fresh is not.</summary>
        public static bool ItemConditionIsFrozen(string? condition)
        {
            string value = NormalizeItemCondition(condition);
            return value.Equals("Frozen", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("PF", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when the catalog marks this item as Frozen or PF.</summary>
        public static bool ItemIsFrozen(string? itemCode) =>
            ItemConditionIsFrozen(ItemMasterField(itemCode, ItemConditionColumn));

        /// <summary>Frozen shelf life in months. Blank or invalid frozen items default to 12.</summary>
        public static int ItemShelfLifeMonths(string? itemCode)
        {
            string raw = ItemMasterField(itemCode, ShelfLifeMonthsColumn);
            if (int.TryParse(raw, out int months) && months > 0)
                return months;
            return ItemIsFrozen(itemCode) ? 12 : 0;
        }

        /// <summary>Sale-by date for a frozen item: purchased date plus shelf-life months, or blank.</summary>
        public static string SaleByDateForItem(string? itemCode, params string[] purchasedDates)
        {
            if (!ItemIsFrozen(itemCode))
                return "";
            DateTime? purchased = null;
            foreach (string raw in purchasedDates)
            {
                if (DateTime.TryParse((raw ?? "").Trim(), out var date))
                {
                    purchased = date.Date;
                    break;
                }
            }

            if (purchased == null)
                return "";
            return purchased.Value.AddMonths(ItemShelfLifeMonths(itemCode)).ToString("MM/dd/yyyy");
        }

        /// <summary>Admin default minimum profit / lb used for new items and blank item fields.</summary>
        public static decimal DefaultMinimumProfit()
        {
            var settings = SqliteInventory.ReadPublicSettings();
            if (settings.TryGetValue(DefaultMinimumProfitKey, out string? raw) &&
                MoneyFormat.TryParse(raw, out decimal amount) &&
                amount >= 0)
                return amount;
            return FallbackMinimumProfit;
        }

        /// <summary>Item minimum profit / lb, or the admin default when the item field is blank.</summary>
        public static decimal ItemMinimumProfit(string? itemCode)
        {
            string stored = ItemMasterField(itemCode, MinimumProfitColumn);
            if (MoneyFormat.TryParse(stored, out decimal amount) && stored.Trim().Length > 0)
                return amount < 0 ? 0 : amount;
            return DefaultMinimumProfit();
        }

        /// <summary>USD text for the default, e.g. $0.05.</summary>
        public static string DefaultMinimumProfitText() =>
            MoneyFormat.Display(DefaultMinimumProfit());

        /// <summary>Price Paid / LB on this purchase lot for the item.</summary>
        public static decimal LotBuyPrice(string? po, string? itemCode)
        {
            foreach (var purchase in MatchingLotPurchases(po, itemCode))
            {
                if (MoneyFormat.TryParse(GetRecord(purchase, "Price Paid / LB"), out decimal price) && price > 0)
                    return price;
            }

            return 0;
        }

        /// <summary>True when this PO lot may sell below item minimum profit.</summary>
        public static bool LotOverridesMinimumProfit(string? po, string? itemCode)
        {
            foreach (var purchase in MatchingLotPurchases(po, itemCode))
            {
                if (IsYes(GetRecord(purchase, OverrideMinimumProfitColumn)))
                    return true;
            }

            return false;
        }

        /// <summary>Lowest allowed sell / lb, or 0 when there is no floor (override or no cost/min).</summary>
        public static decimal MinimumSellPrice(string? po, string? itemCode)
        {
            if (LotOverridesMinimumProfit(po, itemCode))
                return 0;
            decimal need = LotBuyPrice(po, itemCode) + ItemMinimumProfit(itemCode);
            return need > 0 ? need : 0;
        }

        /// <summary>Pounds still on this purchase lot for the item, ignoring sales on excludeSo.</summary>
        public static decimal LotRemaining(string? po, string? itemCode, string? excludeSo = null)
        {
            decimal bought = 0;
            foreach (var purchase in MatchingLotPurchases(po, itemCode))
            {
                if (IsWaitingAdd(purchase))
                    continue;
                bought += ParseMoney(GetRecord(purchase, "Volume"));
            }

            decimal sold = 0;
            string item = (itemCode ?? "").Trim();
            string lot = NormalizePo(po);
            string skip = (excludeSo ?? "").Trim();
            if (item.Length == 0 || lot.Length == 0)
                return bought;
            foreach (var sale in ReadRecords(Sales))
            {
                if (IsWaitingAdd(sale))
                    continue;
                if (!GetRecord(sale, "Item Code").Trim().Equals(item, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!NormalizePo(GetRecord(sale, "PO #")).Equals(lot, StringComparison.OrdinalIgnoreCase) &&
                    !NormalizePo(GetRecord(sale, "Lot #")).Equals(lot, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (skip.Length > 0 &&
                    GetRecord(sale, "SO #").Trim().Equals(skip, StringComparison.OrdinalIgnoreCase))
                    continue;
                sold += ParseMoney(GetRecord(sale, "Volume"));
            }

            return bought - sold;
        }

        /// <summary>Null when the sell price meets the lot floor; otherwise a message for the sales form.</summary>
        public static string? SellPriceError(string? itemCode, string? po, string? sellText)
        {
            if (!MoneyFormat.TryParse(sellText, out decimal sell) || sell <= 0)
                return null;
            decimal need = MinimumSellPrice(po, itemCode);
            if (need <= 0 || sell + 0.0005m >= need)
                return null;
            decimal buy = LotBuyPrice(po, itemCode);
            decimal min = ItemMinimumProfit(itemCode);
            return "Sell price must be at least " + MoneyFormat.Display(need) +
                   " / lb (lot " + MoneyFormat.Display(buy) +
                   " + minimum profit " + MoneyFormat.Display(min) +
                   "). Check Override min. profit on this lot in Inventory details to sell below that.";
        }

        /// <summary>Persist the inventory-details override onto every purchase line for this PO and item.</summary>
        public static MutateResult SetLotMinimumProfitOverride(string? po, string? itemCode, bool on)
        {
            EnsurePurchaseColumns();
            string flag = on ? "Yes" : "No";
            MutateResult last = MutateResult.Saved();
            bool any = false;
            foreach (var purchase in MatchingLotPurchases(po, itemCode).ToList())
            {
                any = true;
                purchase[OverrideMinimumProfitColumn] = flag;
                last = MutateUpdate(
                    PurchaseSales,
                    row => SameLotPurchase(row, po, itemCode),
                    purchase);
                if (!last.Ok)
                    return last;
            }

            return any ? last : MutateResult.Deny("Could not find that lot.");
        }

        private static IEnumerable<Dictionary<string, string>> MatchingLotPurchases(string? po, string? itemCode)
        {
            string needle = NormalizePo(po);
            itemCode = (itemCode ?? "").Trim();
            if (needle.Length == 0 || itemCode.Length == 0)
                yield break;
            foreach (var purchase in ReadAllRecords(PurchaseSales))
            {
                if (SameLotPurchase(purchase, po, itemCode))
                    yield return purchase;
            }
        }

        /// <summary>Yes / true / 1 stored on Override Minimum Profit.</summary>
        public static bool IsYes(string? flag)
        {
            flag = (flag ?? "").Trim();
            return flag.Equals("Yes", StringComparison.OrdinalIgnoreCase) ||
                   flag.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                   flag.Equals("1", StringComparison.OrdinalIgnoreCase);
        }

        private static bool SameLotPurchase(Dictionary<string, string> purchase, string? po, string? itemCode) =>
            NormalizePo(GetRecord(purchase, "PO #")).Equals(NormalizePo(po), StringComparison.OrdinalIgnoreCase) &&
            GetRecord(purchase, "Item Code").Trim().Equals((itemCode ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>Pack size stored on the item catalog for this code, or blank.</summary>
        public static string ItemPackSize(string? itemCode) =>
            ItemMasterField(itemCode, "Pack Size");

        /// <summary>A field from the item catalog for this item code, or blank when the item is missing.</summary>
        public static string ItemMasterField(string? itemCode, string column)
        {
            itemCode = (itemCode ?? "").Trim();
            column = (column ?? "").Trim();
            if (itemCode.Length == 0 || column.Length == 0)
                return "";

            foreach (var record in ReadAllRecords(ItemCodes))
            {
                if (GetRecord(record, "Code").Equals(itemCode, StringComparison.OrdinalIgnoreCase))
                    return GetRecord(record, column).Trim();
            }

            return "";
        }

        /// <summary>First purchase row whose PO # matches, allowing a prefix fallback.</summary>
        public static Dictionary<string, string>? FindPurchaseByPo(string? poNumber)
        {
            return FindByNormalized(PurchaseSales, "PO #", poNumber);
        }

        /// <summary>Every purchase line on this PO (one row per item).</summary>
        public static List<Dictionary<string, string>> FindPurchasesByPo(string? poNumber, bool includeHidden = false)
        {
            // Purchase lines whose PO # matches poNumber.
            var result = new List<Dictionary<string, string>>();
            string needle = NormalizePo(poNumber);
            // PO number is blank after normalize: every purchase with an empty PO # would match.
            if (needle.Length == 0)
                return result;

            foreach (var purchase in includeHidden ? ReadAllRecords(PurchaseSales) : ReadRecords(PurchaseSales))
            {
                // This purchase's PO equals the requested PO: collect every line on that lot.
                if (NormalizePo(GetRecord(purchase, "PO #"))
                    .Equals(needle, StringComparison.OrdinalIgnoreCase))
                    result.Add(purchase);
            }

            return result;
        }

        /// <summary>Every sale whose customer PO matches <paramref name="poNumber"/>.</summary>
        public static List<Dictionary<string, string>> FindSalesByPo(string? poNumber, bool includeHidden = false)
        {
            // Sales whose customer PO matches poNumber.
            var result = new List<Dictionary<string, string>>();
            string needle = NormalizePo(poNumber);
            // PO is blank: would match every sale with a blank customer PO.
            if (needle.Length == 0)
                return result;

            foreach (var sale in includeHidden ? ReadAllRecords(Sales) : ReadRecords(Sales))
            {
                // Sale's customer PO matches the requested lot.
                if (NormalizePo(SalePo(sale)).Equals(needle, StringComparison.OrdinalIgnoreCase))
                    result.Add(sale);
            }

            return result;
        }

        /// <summary>Every sales line with this SO #, including hidden waiting-delete rows when requested.</summary>
        public static List<Dictionary<string, string>> FindSalesBySo(string? soNumber, bool includeHidden = false)
        {
            var result = new List<Dictionary<string, string>>();
            string needle = (soNumber ?? "").Trim();
            if (needle.Length == 0)
                return result;

            foreach (var sale in includeHidden ? ReadAllRecords(Sales) : ReadRecords(Sales))
            {
                if (GetRecord(sale, "SO #").Trim().Equals(needle, StringComparison.OrdinalIgnoreCase))
                    result.Add(sale);
            }

            return result;
        }

        /// <summary>Customer PO for a sale. Stored in Invoice # after Lot # was removed.</summary>
        public static string SalePo(Dictionary<string, string> record)
        {
            // After the Lot # drop, Invoice # holds the customer PO.
            string customerPo = GetRecord(record, "Invoice #").Trim();
            // Invoice # cell has a customer PO: that's the stored customer PO after the Lot # drop.
            if (customerPo.Length > 0)
                return customerPo;

            string named = GetRecord(record, "Customer PO").Trim();
            // Customer PO column is filled: some schemas store the customer PO under that name.
            if (named.Length > 0)
                return named;

            // Pre-migration rows with a Lot # column stored the customer PO in PO #.
            if (record.Keys.Any(k => k.Equals("Lot #", StringComparison.OrdinalIgnoreCase)))
                return GetRecord(record, "PO #").Trim();

            return "";
        }

        /// <summary>Purchase PO for a sale. PO # is the lot; Lot # is only a fallback for old rows.</summary>
        public static string SaleLot(Dictionary<string, string> record)
        {
            string po = GetRecord(record, "PO #").Trim();
            // PO # has a lot number: that's the purchase PO; Lot # is only a fallback for old rows.
            if (po.Length > 0)
                return po;

            return GetRecord(record, "Lot #").Trim();
        }

        /// <summary>Purchase-order suggestions for an item: PO # - vendor, field stores only the PO #.</summary>
        internal static List<LookupSuggest.Hit> PurchasePosForItem(string itemCode)
        {
            itemCode = (itemCode ?? "").Trim();
            var groups = new Dictionary<string, LookupSuggest.Hit>(StringComparer.OrdinalIgnoreCase);
            // No item code to filter: scanning all purchases would suggest every PO in the table.
            if (itemCode.Length == 0)
                return new List<LookupSuggest.Hit>();

            foreach (var purchase in ReadRecords(PurchaseSales))
            {
                if (IsWaitingAdd(purchase))
                    continue;
                string stored = GetRecord(purchase, "Item Code").Trim().Replace(" ", "");
                if (!stored.Equals(itemCode.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
                    continue;
                string po = GetRecord(purchase, "PO #").Trim();
                if (po.Length == 0)
                    continue;
                string key = NormalizePo(po);
                if (groups.ContainsKey(key))
                    continue;
                string vendor = GetRecordAny(purchase, "Vendor", "Name");
                groups[key] = new LookupSuggest.Hit(po, vendor, GetRecord(purchase, "Vendor Code"));
            }

            return groups.Values
                .OrderBy(hit => hit.Code, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>First sale matching a customer PO, optional customer, and optional item.</summary>
        public static Dictionary<string, string>? FindSaleByPo(
            string? poNumber,
            string? customerCode = null,
            string? customerName = null,
            string? itemCode = null)
        {
            return FindSale(poNumber, "PO #", customerCode, customerName, 3, itemCode);
        }

        /// <summary>First sale matching an SO #, optional customer, and optional item.</summary>
        public static Dictionary<string, string>? FindSaleBySo(
            string? soNumber,
            string? customerCode = null,
            string? customerName = null,
            string? itemCode = null)
        {
            return FindSale(soNumber, "SO #", customerCode, customerName, 3, itemCode);
        }

        /// <summary>Sale+purchase source row for invoicing: first match, or the line for <paramref name="itemCode"/>.</summary>
        public static Dictionary<string, string>? FindInvoiceSource(
            string? key,
            string? customerCode = null,
            string? customerName = null,
            string? itemCode = null)
        {
            var all = FindInvoiceSourcesForKey(key, customerCode, customerName);
            // No invoice source lines for this key: return null rather than all[0], which would throw.
            if (all.Count == 0)
                return null;

            string item = (itemCode ?? "").Trim();
            // No item filter: the first matching line is the source row for invoicing.
            if (item.Length == 0)
                return all[0];

            // record is one merged sale+purchase line; keep the line whose Item Code matches.
            return all.FirstOrDefault(record =>
                GetRecord(record, "Item Code").Equals(item, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Visible invoice row whose Invoice # matches, or null.</summary>
        public static Dictionary<string, string>? FindInvoiceByNumber(string? invoiceNumber)
        {
            string needle = (invoiceNumber ?? "").Trim();
            if (needle.Length == 0)
                return null;

            foreach (var record in ReadRecords(Invoices))
            {
                if (GetRecord(record, "Invoice #").Trim()
                    .Equals(needle, StringComparison.OrdinalIgnoreCase))
                    return record;
            }

            return null;
        }

        /// <summary>True when an invoice row already uses this number (case-insensitive).</summary>
        public static bool InvoiceNumberExists(string? invoiceNumber)
        {
            string needle = (invoiceNumber ?? "").Trim();
            // Invoice number is blank: empty would match every blank Invoice # cell.
            if (needle.Length == 0)
                return false;

            // record is one visible invoice row checked for a duplicate number.
            foreach (var record in ReadRecords(Invoices))
            {
                // This invoice row already uses that number: uniqueness check for new invoice numbers.
                if (GetRecord(record, "Invoice #").Trim()
                    .Equals(needle, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>True when Lines Json holds at least one line; fills the invoice number from the row if blank.</summary>
        internal static bool TryInvoiceDraft(Dictionary<string, string> invoice, out InvoiceDraft draft)
        {
            draft = InvoiceDraft.FromJson(GetRecord(invoice, InvoiceLinesColumn)) ?? new InvoiceDraft();
            // Lines Json parsed to at least one line: empty draft is not a usable invoice body.
            if (draft.Lines.Count > 0)
            {
                // JSON did not store the invoice number: fill it from the Invoice # cell so the editor has a number.
                if (draft.InvoiceNumber.Length == 0)
                    draft.InvoiceNumber = GetRecord(invoice, "Invoice #").Trim();
                return true;
            }

            return false;
        }

        /// <summary>
        /// Issued invoice for this sale: SO # first, then customer PO.
        /// Waiting-delete still counts until Review Accept removes the row.
        /// </summary>
        internal static Dictionary<string, string>? FindIssuedInvoiceForSale(Dictionary<string, string> sale)
        {
            string so = GetRecord(sale, "SO #").Trim();
            if (so.Length > 0)
            {
                var invoice = FindInvoiceByOrder(so, received: false);
                if (invoice != null)
                    return invoice;
            }

            string po = SalePo(sale);
            if (po.Length > 0 &&
                !po.Equals(so, StringComparison.OrdinalIgnoreCase))
                return FindInvoiceByOrder(po, received: false);

            return null;
        }

        /// <summary>True when this sale already has an issued invoice, so Invoice / Add to Invoice stay off.</summary>
        internal static bool SaleAlreadyInvoiced(Dictionary<string, string> sale) =>
            FindIssuedInvoiceForSale(sale) != null;

        internal const string SaleStatusOpen = "Open";
        internal const string SaleStatusReadyToInvoice = "Ready to Invoice";
        internal const string SaleStatusClosed = "Closed";

        /// <summary>Status cell on a sales line (Open, Ready to Invoice, Closed, or a legacy value).</summary>
        internal static string SaleStatusOf(Dictionary<string, string> sale) =>
            GetRecord(sale, "Status").Trim();

        /// <summary>True when Status is Closed (invoiced, or stamped Closed).</summary>
        internal static bool SaleIsClosed(Dictionary<string, string> sale) =>
            SaleStatusOf(sale).Equals(SaleStatusClosed, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when Edit sales order is allowed: Status is not Closed.</summary>
        internal static bool SaleCanEdit(Dictionary<string, string> sale) =>
            !SaleIsClosed(sale);

        /// <summary>True when the sales order is Ready to Invoice, so Invoice / Add to Invoice can run.</summary>
        internal static bool SaleIsReadyToInvoice(Dictionary<string, string> sale) =>
            SaleStatusOf(sale).Equals(SaleStatusReadyToInvoice, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when Invoice / Add to Invoice should be enabled: ready, and no issued invoice yet.</summary>
        internal static bool SaleCanInvoice(Dictionary<string, string> sale) =>
            SaleIsReadyToInvoice(sale) && !SaleAlreadyInvoiced(sale);

        /// <summary>
        /// True when Ready to Invoice can still be set: no issued invoice, and Status is not already Ready.
        /// Closed without an invoice can be marked Ready again so the order is not stuck.
        /// </summary>
        internal static bool SaleCanMarkReadyToInvoice(Dictionary<string, string> sale)
        {
            // An issued invoice already exists: Status will be Closed; do not mark Ready again.
            if (SaleAlreadyInvoiced(sale))
                return false;
            return !SaleIsReadyToInvoice(sale);
        }

        /// <summary>Every visible sales line on this SO #, or the same customer PO when SO # is blank.</summary>
        internal static List<Dictionary<string, string>> SalesLinesForOrder(Dictionary<string, string> sale)
        {
            string so = GetRecord(sale, "SO #").Trim();
            if (so.Length > 0)
                return FindSalesBySo(so);
            return FindSalesByPo(SalePo(sale));
        }

        /// <summary>
        /// Set Status on every line of this sales order. Confirm-first queues Review; sales Auto writes live.
        /// Each line is a full-row MutateUpdate so missing columns are not blanked.
        /// </summary>
        internal static MutateResult SetSalesOrderStatus(Dictionary<string, string> sale, string status)
        {
            string next = (status ?? "").Trim();
            // Status is blank: Open is the create default and the only safe fallback.
            if (next.Length == 0)
                next = SaleStatusOpen;

            var lines = SalesLinesForOrder(sale);
            // Lookup returned nothing: still update the clicked row so the button is not a no-op.
            if (lines.Count == 0)
                lines.Add(sale);

            MutateResult last = MutateResult.Saved();
            foreach (var line in lines)
            {
                var values = new Dictionary<string, string>(line, StringComparer.OrdinalIgnoreCase);
                values["Status"] = next;
                var identity = IdentityOf(Sales, line);
                last = MutateUpdate(Sales, row => MatchesIdentity(identity, row), values);
                // One line was denied: stop so the rest of the order is not half-updated.
                if (!last.Ok)
                    return last;
            }

            return last;
        }

        /// <summary>
        /// Live Status stamp on every matching sales line (no Review). Used when an issued invoice
        /// is actually saved or actually deleted.
        /// </summary>
        internal static int StampSalesOrderStatus(string? soNumber, string? customerPo, string status)
        {
            string so = (soNumber ?? "").Trim();
            string po = NormalizePo(customerPo);
            // Both keys blank: would stamp every sale with a blank SO and customer PO.
            if (so.Length == 0 && po.Length == 0)
                return 0;

            string next = (status ?? "").Trim();
            if (next.Length == 0)
                next = SaleStatusOpen;

            return UpdateRecords(Sales, record =>
            {
                string rowSo = GetRecord(record, "SO #").Trim();
                // SO # was provided: stamp that order only, even when PO # also matches other sales.
                if (so.Length > 0)
                    return rowSo.Equals(so, StringComparison.OrdinalIgnoreCase);
                return SalePo(record).Equals(po, StringComparison.OrdinalIgnoreCase);
            }, record => record["Status"] = next);
        }

        /// <summary>Issued invoice is live: every sales line on that SO is Closed.</summary>
        internal static void CloseSalesOrderFromInvoice(Dictionary<string, string> invoice)
        {
            // Vendor invoices do not close a customer sales order.
            if (IsReceivedInvoice(invoice))
                return;
            StampSalesOrderStatus(
                GetRecord(invoice, "SO #"),
                GetRecord(invoice, "PO #"),
                SaleStatusClosed);
        }

        /// <summary>
        /// Issued invoice is actually gone: sales Status goes back to Ready to Invoice
        /// so Invoice / Add to Invoice can run again.
        /// </summary>
        internal static void ReopenSalesOrderFromInvoice(Dictionary<string, string> invoice)
        {
            // Vendor invoices never stamped sales Closed.
            if (IsReceivedInvoice(invoice))
                return;
            StampSalesOrderStatus(
                GetRecord(invoice, "SO #"),
                GetRecord(invoice, "PO #"),
                SaleStatusReadyToInvoice);
        }

        /// <summary>Issued invoice by SO #, or received invoice by PO # (falling back to SO #).</summary>
        internal static Dictionary<string, string>? FindInvoiceByOrder(string number, bool received)
        {
            string needle = NormalizePo(number);
            // Order number is blank: would match invoices with empty PO/SO.
            if (needle.Length == 0)
                return null;

            // record is one visible invoice row that may belong to this SO or PO.
            foreach (var record in ReadRecords(Invoices))
            {
                // This invoice's issued/received side does not match the lookup: issued SO lookup must not return a vendor PO invoice with the same number.
                if (IsReceivedInvoice(record) != received)
                    continue;

                string order = received
                    ? FirstNonEmpty(GetRecord(record, "PO #"), GetRecord(record, "SO #"))
                    : GetRecord(record, "SO #");
                // This invoice's order number matches the requested SO/PO.
                if (NormalizePo(order).Equals(needle, StringComparison.OrdinalIgnoreCase))
                    return record;
            }

            return null;
        }

        /// <summary>First non-blank trimmed value, used when received invoices store the order on PO # or SO #.</summary>
        private static string FirstNonEmpty(params string[] values)
        {
            foreach (var value in values)
            {
                // This candidate has text: received invoices store the order on PO # or SO #.
                if (!string.IsNullOrWhiteSpace(value))
                    return value.Trim();
            }

            return "";
        }

        /// <summary>Insert or update the invoices table from an editor draft, preserving Paid when already set.</summary>
        internal static MutateResult UpsertInvoiceFromDraft(
            InvoiceDraft draft,
            DateTime due,
            string? existingNumber = null)
        {
            string number = (draft.InvoiceNumber ?? "").Trim();
            // Draft has no invoice number: the invoices table is keyed by Invoice #; blank would collide.
            if (number.Length == 0)
                throw new InvalidOperationException("Enter an invoice number.");

            string matchNumber = (existingNumber ?? "").Trim();
            if (matchNumber.Length == 0)
                matchNumber = number;

            Dictionary<string, string>? existing = null;
            // record is an invoice row (including blocked) checked as the existing row to update.
            foreach (var record in ReadAllRecords(Invoices))
            {
                // This row is not the invoice being upserted: keep scanning for the existing row.
                if (!GetRecord(record, "Invoice #").Trim()
                        .Equals(matchNumber, StringComparison.OrdinalIgnoreCase))
                    continue;
                existing = record;
                break;
            }

            var values = existing == null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(existing, StringComparer.OrdinalIgnoreCase);

            decimal paid = ParseMoney(GetRecord(values, "Paid"));
            decimal total = draft.InvoiceTotal;
            values["Invoice #"] = number;
            values[InvoiceTypeColumn] = draft.Received ? InvoiceTypeReceived : InvoiceTypeIssued;
            values["SO #"] = draft.SoNumber ?? "";
            values["PO #"] = draft.PoNumber ?? "";
            values["Customer Code"] = draft.Received ? "" : (draft.CustomerCode ?? "");
            values["Customer"] = draft.Received ? "" : (draft.CustomerName ?? "");
            values["Vendor Code"] = draft.Received ? (draft.VendorCode ?? "") : "";
            values["Vendor"] = draft.Received ? (draft.VendorName ?? "") : "";
            values["Ship Date"] = CsvIO.Date(draft.ShipDate);
            values["Due Date"] = CsvIO.Date(due);
            values["Amount"] = CsvIO.Money((double)total);
            // Paid cell is blank: keep an explicit empty Paid so outstanding can fall back to Amount minus Paid.
            if (GetRecord(values, "Paid").Length == 0)
                values["Paid"] = "";
            values["Outstanding"] = CsvIO.Money((double)Math.Max(0m, total - paid));
            // Status is blank: default new invoices to Open so they appear in outstanding.
            if (GetRecord(values, "Status").Length == 0)
                values["Status"] = "Open";
            values[InvoiceDateColumn] = CsvIO.Date(draft.InvoiceDate);
            values["Terms"] = draft.Terms ?? "";
            values["Ship Via"] = draft.ShipVia ?? "";
            values["Sales Rep"] = draft.SalesRep ?? "";
            values["Sold To"] = draft.SoldTo ?? "";
            values["Ship To"] = draft.ShipTo ?? "";
            values["Discount"] = draft.Discount.ToString("0.##", CultureInfo.InvariantCulture);
            values["Freight"] = draft.Freight.ToString("0.##", CultureInfo.InvariantCulture);
            values[FreightCompanyColumn] = draft.FreightCompany ?? "";
            values["Tax"] = draft.TaxRate.ToString("0.##", CultureInfo.InvariantCulture);
            values[InvoiceTaxModeColumn] = draft.TaxIsPercent ? "%" : "#";
            values[InvoiceLinesColumn] = draft.ToJson();

            // Insert vs update outcome; denied writes must surface result.Message.
            MutateResult result = existing == null
                ? MutateInsert(Invoices, values)
                : MutateUpdate(
                    Invoices,
                    row => GetRecord(row, "Invoice #").Trim()
                        .Equals(matchNumber, StringComparison.OrdinalIgnoreCase),
                    values);
            // Insert/update was denied or failed: surface the access/error message instead of silently skipping.
            if (!result.Ok)
                throw new InvalidOperationException(result.Message);
            // Issued invoice is live (not waiting in Review): sales Status becomes Closed.
            if (!result.Queued && !draft.Received)
                CloseSalesOrderFromInvoice(values);
            return result;
        }

        /// <summary>Sale+purchase lines that belong on an invoice, matched by invoice # and/or SO #.</summary>
        public static List<Dictionary<string, string>> FindInvoiceSourcesForInvoice(
            string? invoiceNumber,
            string? soNumber,
            string? customerCode = null,
            string? customerName = null)
        {
            // Merged sale+purchase lines that belong on this invoice.
            var result = new List<Dictionary<string, string>>();
            string invoice = (invoiceNumber ?? "").Trim();
            string so = NormalizePo(soNumber);
            // Both invoice # and SO # are blank: would match every sale.
            if (invoice.Length == 0 && so.Length == 0)
                return result;

            var seenItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var sale in ReadRecords(Sales))
            {
                // Sale is not this customer: other customers' lines would appear on this invoice.
                if (!MatchesCustomer(sale, customerCode, customerName))
                    continue;

                string saleInvoice = GetRecord(sale, "Invoice #").Trim();
                string saleSo = NormalizePo(GetRecord(sale, "SO #"));
                bool matchInvoice = invoice.Length > 0 &&
                    saleInvoice.Equals(invoice, StringComparison.OrdinalIgnoreCase);
                bool matchSo = so.Length > 0 &&
                    saleSo.Equals(so, StringComparison.OrdinalIgnoreCase);
                // Sale matches neither invoice # nor SO #: skip unrelated sales.
                if (!matchInvoice && !matchSo)
                    continue;

                var purchase = FindPurchaseByPo(SaleLot(sale));
                string item = GetRecord(sale, "Item Code").Trim();
                string distinct = item.Length > 0 ? item : GetRecord(sale, "Description").Trim();
                // No item code or description: still need a unique key so seenItems can de-dupe blank lines.
                if (distinct.Length == 0)
                    distinct = result.Count.ToString();
                // This item is already added: one invoice line per item even if multiple sale rows exist.
                if (!seenItems.Add(distinct))
                    continue;

                result.Add(MergeSaleAndPurchase(sale, purchase));
            }

            return result;
        }

        /// <summary>SO # suggestion rows grouped by order, with customer name and item count.</summary>
        internal static List<LookupSuggest.Hit> SalesOrderSuggestHits() =>
            OrderSuggestHits(
                Sales,
                "SO #",
                "SO",
                new[] { "Customer", "Customer Name" },
                new[] { "Customer Code", "Cust ID" },
                purchase: false);

        /// <summary>PO # suggestion rows grouped by order, with vendor name and item count.</summary>
        internal static List<LookupSuggest.Hit> PurchaseOrderSuggestHits() =>
            OrderSuggestHits(
                PurchaseSales,
                "PO #",
                "PO",
                new[] { "Vendor", "Name", "Company" },
                new[] { "Vendor Code", "Code" },
                purchase: true);

        /// <summary>Group order lines by number and build lookup hits for the suggestion list.</summary>
        private static List<LookupSuggest.Hit> OrderSuggestHits(
            string table,
            string numberColumn,
            string kind,
            string[] partyNameColumns,
            string[] partyCodeColumns,
            bool purchase)
        {
            var groups = new Dictionary<string, OrderSuggest>(StringComparer.OrdinalIgnoreCase);
            // record is one order line (sale or purchase) grouped by SO # or PO #.
            foreach (var record in ReadRecords(table))
            {
                string number = GetRecord(record, numberColumn).Trim();
                // Order number is blank: do not group blank SO/PO as one suggestion.
                if (number.Length == 0)
                    continue;

                // Normalized order number used as the group key.
                string key = NormalizePo(number);
                // First line for this order number: start a new group; later lines only increment item count.
                if (!groups.TryGetValue(key, out var group))
                {
                    group = new OrderSuggest
                    {
                        Number = number,
                        Party = GetRecordAny(record, partyNameColumns),
                        Code = GetRecordAny(record, partyCodeColumns)
                    };
                    groups[key] = group;
                }

                group.Items++;
                // First line had no party name: fill party from a later line on the same order.
                if (group.Party.Length == 0)
                    group.Party = GetRecordAny(record, partyNameColumns);
                // First line had no party code: same backfill for code.
                if (group.Code.Length == 0)
                    group.Code = GetRecordAny(record, partyCodeColumns);
            }

            var hits = new List<LookupSuggest.Hit>();
            foreach (var group in groups.Values)
            {
                string items = group.Items == 1 ? "1 item" : group.Items + " items";
                // Suggestion subtitle: party name and item count, or item count alone.
                string body = group.Party.Length > 0
                    ? group.Party + " - " + items
                    : items;
                // These groups are purchase orders: mark the hint so PO vs SO suggestions are distinguishable.
                if (purchase)
                    body += " · purchase";
                hits.Add(new LookupSuggest.Hit(
                    group.Number,
                    body,
                    kind,
                    group.Party + " " + group.Code + " " + kind));
            }

            hits.Sort((a, b) => string.Compare(a.Code, b.Code, StringComparison.OrdinalIgnoreCase));
            return hits;
        }

        /// <summary>Accumulator while grouping order lines for lookup suggestions.</summary>
        private sealed class OrderSuggest
        {
            public string Number { get; set; } = "";
            public string Party { get; set; } = "";
            public string Code { get; set; } = "";
            public int Items { get; set; }
        }

        /// <summary>Sale+purchase lines for a PO or SO key; short keys are ignored unless salesOrderOnly.</summary>
        public static List<Dictionary<string, string>> FindInvoiceSourcesForKey(
            string? key,
            string? customerCode = null,
            string? customerName = null,
            bool salesOrderOnly = false)
        {
            // Merged sale+purchase lines for this PO or SO key.
            var result = new List<Dictionary<string, string>>();
            string needle = NormalizePo(key);
            // Key is blank: would match every sale.
            if (needle.Length == 0)
                return result;
            // Short PO fragments would match too many lots while typing.
            if (!salesOrderOnly && needle.Length < 3)
                return result;

            var seenItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var sale in ReadRecords(Sales))
            {
                // Sale is not this customer: other customers' lots would fill the invoice.
                if (!MatchesCustomer(sale, customerCode, customerName))
                    continue;

                string salePo = NormalizePo(SalePo(sale));
                string so = NormalizePo(GetRecord(sale, "SO #"));
                bool matchSo = so.Equals(needle, StringComparison.OrdinalIgnoreCase);
                // Caller asked for SO matches only: PO equality would pull in customer-PO lots with the same digits as an SO.
                if (salesOrderOnly)
                {
                    // This sale's SO does not match the needle: skip when salesOrderOnly.
                    if (!matchSo)
                        continue;
                }
                // Sale's customer PO and SO both miss the needle: skip unrelated sales when matching either key.
                else if (!salePo.Equals(needle, StringComparison.OrdinalIgnoreCase) && !matchSo)
                    continue;

                var purchase = FindPurchaseByPo(SaleLot(sale));

                string item = GetRecord(sale, "Item Code").Trim();
                string distinct = item.Length > 0 ? item : GetRecord(sale, "Description").Trim();
                // No item/description: still need a unique seenItems key.
                if (distinct.Length == 0)
                    distinct = result.Count.ToString();
                // Item already included: one line per item.
                if (!seenItems.Add(distinct))
                    continue;

                result.Add(MergeSaleAndPurchase(sale, purchase));
            }

            return result;
        }

        /// <summary>Purchase lines for a PO, optionally limited to a vendor; short keys ignored unless allowShort.</summary>
        public static List<Dictionary<string, string>> FindPurchaseSourcesForKey(
            string? key,
            string? vendorCode = null,
            string? vendorName = null,
            bool allowShort = false)
        {
            // Purchase lines for this PO, optionally limited to a vendor.
            var result = new List<Dictionary<string, string>>();
            string needle = NormalizePo(key);
            // PO key is blank: would return every purchase.
            if (needle.Length == 0)
                return result;
            // Short PO fragment while typing and short keys are not allowed: 1-2 char needles match too many lots.
            if (!allowShort && needle.Length < 3)
                return result;

            var seenItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var purchase in ReadRecords(PurchaseSales))
            {
                // Purchase is not this vendor: other vendors' POs would appear.
                if (!MatchesVendor(purchase, vendorCode, vendorName))
                    continue;

                string po = NormalizePo(GetRecord(purchase, "PO #"));
                // This purchase's PO does not match the needle: skip other lots.
                if (!po.Equals(needle, StringComparison.OrdinalIgnoreCase))
                    continue;

                string item = GetRecord(purchase, "Item Code").Trim();
                string distinct = item.Length > 0 ? item : GetRecord(purchase, "Description").Trim();
                // No item/description: still need a unique seenItems key.
                if (distinct.Length == 0)
                    distinct = result.Count.ToString();
                // Item already added: one line per item on the PO.
                if (!seenItems.Add(distinct))
                    continue;

                result.Add(purchase);
            }

            return result;
        }

        /// <summary>Distinct purchase PO numbers for autocomplete, optionally filtered by vendor.</summary>
        public static AutoCompleteStringCollection PurchasePoSuggestions(
            string? vendorCode = null,
            string? vendorName = null)
        {
            var source = new AutoCompleteStringCollection();
            // record is a purchase line whose PO # may be offered in autocomplete.
            foreach (var record in ReadRecords(PurchaseSales))
            {
                // Purchase is not this vendor: autocomplete would list other vendors' POs.
                if (!MatchesVendor(record, vendorCode, vendorName))
                    continue;

                string po = GetRecord(record, "PO #").Trim();
                // PO is blank or already in the list: skip empty and duplicate suggestions.
                if (po.Length == 0 || source.Contains(po))
                    continue;
                source.Add(po);
            }

            return source;
        }

        /// <summary>Sale+purchase lines whose customer PO matches a key of at least three characters.</summary>
        public static List<Dictionary<string, string>> FindSalesOrderSourcesForKey(
            string? key,
            string? customerCode = null,
            string? customerName = null)
        {
            // Merged sale+purchase lines whose customer PO matches the key.
            var result = new List<Dictionary<string, string>>();
            string needle = NormalizePo(key);
            // Key is shorter than three characters: short fragments match too many customer POs while typing.
            if (needle.Length < 3)
                return result;

            foreach (var sale in ReadRecords(Sales))
            {
                // Sale is not this customer: other customers' lots would fill the sales order.
                if (!MatchesCustomer(sale, customerCode, customerName))
                    continue;

                string salePo = NormalizePo(SalePo(sale));
                // Sale's customer PO does not match the needle: skip unrelated lots.
                if (!salePo.Equals(needle, StringComparison.OrdinalIgnoreCase))
                    continue;

                var purchase = FindPurchaseByPo(SaleLot(sale));
                result.Add(MergeSaleAndPurchase(sale, purchase));
            }

            return result;
        }

        /// <summary>Write SO # (and optional freight company/terms) onto matching sale lines that have no conflicting SO.</summary>
        public static int AssignSalesOrderNumber(
            IEnumerable<string> purchaseOrders,
            string? customerCode,
            string? customerName,
            string soNumber,
            string? freightCompany = null,
            string? freightTerms = null)
        {
            soNumber = (soNumber ?? "").Trim();
            // No SO number to assign: writing empty would clear existing SO #s.
            if (soNumber.Length == 0)
                return 0;

            var pos = new HashSet<string>(
                purchaseOrders
                    .Select(NormalizePo)
                    .Where(po => po.Length > 0),
                StringComparer.OrdinalIgnoreCase);
            // No POs in the set: would match every sale for the customer.
            if (pos.Count == 0)
                return 0;

            string company = (freightCompany ?? "").Trim();
            string terms = (freightTerms ?? "").Trim();
            // record is a sale row being considered for SO # assignment.
            return UpdateRecords(Sales, record =>
            {
                // Sale is not this customer: do not stamp another customer's lines.
                if (!MatchesCustomer(record, customerCode, customerName))
                    return false;
                // Sale's customer PO is not in the requested lots: would assign SO to the wrong purchase.
                if (!pos.Contains(NormalizePo(SalePo(record))))
                    return false;

                string existing = GetRecord(record, "SO #").Trim();
                return existing.Length == 0 ||
                       existing.Equals(soNumber, StringComparison.OrdinalIgnoreCase);
            }, record =>
            {
                record["SO #"] = soNumber;
                // Freight company was provided: do not overwrite freight with blank when only assigning SO #.
                if (company.Length > 0)
                    record[FreightCompanyColumn] = company;
                if (terms.Length > 0)
                    record[FreightTermsColumn] = terms;
            });
        }

        /// <summary>Apply <paramref name="mutate"/> to every matching live row and notify pages.</summary>
        public static int UpdateRecords(
            string baseName,
            Func<Dictionary<string, string>, bool> match,
            Action<Dictionary<string, string>> mutate)
        {
            // No local folder and no live server session: nothing to update; ReadWithIds would fail.
            if (!HasStore())
                return 0;

            int updated = 0;
            foreach (var (id, map) in SqliteInventory.ReadWithIds(baseName))
            {
                // This row is not one the caller asked to mutate: skip unrelated rows.
                if (!match(map))
                    continue;

                mutate(map);
                // Update succeeded: only count real writes.
                if (SqliteInventory.UpdateById(baseName, id, map))
                    updated++;
            }

            // No rows changed: skip DataChanged so pages do not reload for a no-op.
            if (updated == 0)
                return 0;

            NotifyDataChanged();
            return updated;
        }

        /// <summary>Add missing columns to a table without rewriting existing rows.</summary>
        public static void EnsureFileColumns(string baseName, params string[] columns)
        {
            SqliteInventory.EnsureColumns(baseName, columns);
        }

        /// <summary>Purchase fields first, then non-empty sale fields so the invoice line shows both lots.</summary>
        private static Dictionary<string, string> MergeSaleAndPurchase(
            Dictionary<string, string> sale,
            Dictionary<string, string>? purchase)
        {
            var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // A matching purchase row was found: start merged from purchase fields; missing purchase still returns sale-only.
            if (purchase != null)
            {
                foreach (var pair in purchase)
                    merged[pair.Key] = pair.Value;
            }

            foreach (var pair in sale)
            {
                // Sale cell is non-empty: do not let blank sale cells wipe purchase values.
                if (!string.IsNullOrWhiteSpace(pair.Value))
                    merged[pair.Key] = pair.Value;
            }

            return merged;
        }

        /// <summary>Distinct customer POs for invoice autocomplete, skipping already-used lots.</summary>
        public static AutoCompleteStringCollection InvoicePoSuggestions(
            string? customerCode = null,
            string? customerName = null,
            IEnumerable<string>? excludePos = null)
        {
            var source = new AutoCompleteStringCollection();
            bool filter = !string.IsNullOrWhiteSpace(customerCode) ||
                          !string.IsNullOrWhiteSpace(customerName);
            var skip = new HashSet<string>(
                (excludePos ?? Array.Empty<string>())
                    .Select(NormalizePo)
                    .Where(po => po.Length > 0),
                StringComparer.OrdinalIgnoreCase);

            // record is a sale whose customer PO may be offered as an invoice lot suggestion.
            foreach (var record in ReadRecords(Sales))
            {
                // Sale is not this customer: other customers' POs would appear in autocomplete.
                if (!MatchesCustomer(record, customerCode, customerName))
                    continue;

                string po = SalePo(record);
                // PO is blank, already on the invoice, or already suggested: autocomplete should not re-offer used lots or empties.
                if (po.Length == 0 || skip.Contains(NormalizePo(po)) || source.Contains(po))
                    continue;
                source.Add(po);
            }

            return source;
        }

        /// <summary>True when no vendor filter is set, or the row's vendor code or name matches.</summary>
        public static bool MatchesVendor(
            Dictionary<string, string> record,
            string? vendorCode,
            string? vendorName)
        {
            string code = (vendorCode ?? "").Trim();
            string name = (vendorName ?? "").Trim();
            // No vendor filter: unfiltered callers should see every row.
            if (code.Length == 0 && name.Length == 0)
                return true;

            string recCode = GetRecordAny(record, "Vendor Code", "Code");
            string recName = GetRecordAny(record, "Vendor", "Name", "Company");

            // Both codes are present and equal: match by vendor code even when names differ.
            if (code.Length > 0 && recCode.Length > 0 &&
                recCode.Equals(code, StringComparison.OrdinalIgnoreCase))
                return true;

            // Both names are present and equal: match by name when codes are missing or different.
            if (name.Length > 0 && recName.Length > 0 &&
                PartyLabelMatches(recName, name))
                return true;

            // Vendor master rows store company/DBA separately from the document label.
            if (PartyNameEquals(record, name))
                return true;

            return false;
        }

        /// <summary>True when no customer filter is set, or the row's customer code or name matches.</summary>
        public static bool MatchesCustomer(
            Dictionary<string, string> record,
            string? customerCode,
            string? customerName)
        {
            string code = (customerCode ?? "").Trim();
            string name = (customerName ?? "").Trim();
            // No customer filter: unfiltered callers should see every row.
            if (code.Length == 0 && name.Length == 0)
                return true;

            string recCode = GetRecordAny(record, "Customer Code", "Cust ID");
            string recName = GetRecordAny(record, "Customer", "Customer Name");

            // Both codes are present and equal: match by customer code even when names differ.
            if (code.Length > 0 && recCode.Length > 0 &&
                recCode.Equals(code, StringComparison.OrdinalIgnoreCase))
                return true;

            // Both names are present and equal: match by name when codes are missing or different.
            if (name.Length > 0 && recName.Length > 0 &&
                PartyLabelMatches(recName, name))
                return true;

            // Customer master rows store company/DBA separately from the document label.
            if (PartyNameEquals(record, name))
                return true;

            return false;
        }

        /// <summary>First exact sale match on <paramref name="column"/>, else the first prefix match.</summary>
        private static Dictionary<string, string>? FindSale(
            string? key,
            string column,
            string? customerCode,
            string? customerName,
            int minLength = 3,
            string? itemCode = null)
        {
            string needle = NormalizePo(key);
            // Key is shorter than minLength (default 3): prefix search on 1-2 chars would return the wrong first sale.
            if (needle.Length < minLength)
                return null;

            string item = (itemCode ?? "").Trim();
            Dictionary<string, string>? startsWith = null;
            // record is a visible sale row considered as an exact or prefix match.
            foreach (var record in ReadRecords(Sales))
            {
                // Sale is not this customer: skip other customers' orders.
                if (!MatchesCustomer(record, customerCode, customerName))
                    continue;

                // Caller filtered by item code: multi-item orders would return the wrong line.
                if (item.Length > 0)
                {
                    string recItem = GetRecord(record, "Item Code").Trim();
                    // This sale is a different item: skip other lines on the same SO/PO.
                    if (!recItem.Equals(item, StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                string value = NormalizePo(GetRecord(record, column));
                // This sale has no value in the search column: empty should not prefix-match everything.
                if (value.Length == 0)
                    continue;

                // Exact match: prefer it over a longer prefix hit.
                if (value.Equals(needle, StringComparison.OrdinalIgnoreCase))
                    return record;

                // First prefix match and none kept yet: fallback when no exact match; keep the first so later prefixes do not replace it.
                if (startsWith == null && value.StartsWith(needle, StringComparison.OrdinalIgnoreCase))
                    startsWith = record;
            }

            return startsWith;
        }

        /// <summary>First exact column match, else the first prefix match, ignoring keys shorter than minLength.</summary>
        private static Dictionary<string, string>? FindByNormalized(
            string baseName,
            string column,
            string? key,
            int minLength = 3)
        {
            string needle = NormalizePo(key);
            // Key is shorter than minLength: prefix search on 1-2 chars would return the wrong first row.
            if (needle.Length < minLength)
                return null;

            Dictionary<string, string>? startsWith = null;
            // record is a visible row in baseName considered as an exact or prefix match.
            foreach (var record in ReadRecords(baseName))
            {
                string value = NormalizePo(GetRecord(record, column));
                // This row has no value in the search column: empty should not prefix-match everything.
                if (value.Length == 0)
                    continue;

                // Exact match: prefer it over a longer prefix hit.
                if (value.Equals(needle, StringComparison.OrdinalIgnoreCase))
                    return record;

                // First prefix match and none kept yet: fallback when no exact match.
                if (startsWith == null && value.StartsWith(needle, StringComparison.OrdinalIgnoreCase))
                    startsWith = record;
            }

            return startsWith;
        }

        /// <summary>Next purchase PO from the product-number pattern, or CRC{yy}-10001 by default.</summary>
        public static string NextPurchasePo()
        {
            string pattern = (AppState.ProductNumberPattern ?? "").Trim();
            // ProductNumberPattern is set: use the custom pattern instead of CRC{yy}-10001.
            if (pattern.Length > 0)
                return NextFromPattern(PurchaseSales, "PO #", pattern, AppState.ProductNumberStart);

            int year = (AppState.TermStartDate ?? DateTime.Today).Year % 100;
            string prefix = $"CRC{year:00}-";
            var used = new List<int>();

            // record is any purchase row (including blocked) whose PO # may occupy this year's CRC sequence.
            foreach (var record in ReadAllRecords(PurchaseSales))
            {
                string po = GetRecord(record, "PO #");
                // PO is not this year's CRC prefix: other patterns' numbers would pollute the sequence.
                if (!po.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                string rest = po[prefix.Length..].Trim();
                int i = 0;
                while (i < rest.Length && char.IsDigit(rest[i]))
                    i++;
                // Digits were found after the prefix: skip POs with no numeric tail.
                if (i > 0 && int.TryParse(rest[..i], out int n))
                    used.Add(n);
            }

            return prefix + NextSequenceNumber(used, 10001);
        }

        /// <summary>Next integer for a numeric column, starting at <paramref name="fallback"/>.</summary>
        public static string NextNumber(string baseName, string column, int fallback)
        {
            var used = new List<int>();
            // record is any row whose numeric column may occupy the sequence.
            foreach (var record in ReadAllRecords(baseName))
            {
                // The column is an integer: skip non-numeric cells so they do not crash numbering.
                if (int.TryParse(GetRecord(record, column).Trim(), out int n))
                    used.Add(n);
            }

            return NextSequenceNumber(used, fallback).ToString();
        }

        /// <summary>Next SO # from the sales-order pattern, or 10001, 10002, … if the pattern is blank.</summary>
        public static string NextSalesOrderNumber()
        {
            string pattern = (AppState.SalesOrderPattern ?? "").Trim();
            // SalesOrderPattern is blank: fall back to a plain 10001 sequence.
            if (pattern.Length == 0)
                return NextNumber(Sales, "SO #", 10001);

            return NextFromPattern(Sales, "SO #", pattern, AppState.SalesOrderStart);
        }

        /// <summary>Next SO # without inserting a row, for Settings previews.</summary>
        public static string PreviewSalesOrderNumber() => NextSalesOrderNumber();

        /// <summary>Next purchase PO without inserting a row, for Settings previews.</summary>
        public static string PreviewProductNumber() => NextPurchasePo();

        /// <summary>
        /// Build the next value from a pattern such as CRCyy-####.
        /// yy/yyyy, mm, and dd use today’s date. # is the running number.
        /// </summary>
        private static string NextFromPattern(string baseName, string column, string pattern, string? startText)
        {
            ParseHashPattern(
                ExpandDateTokens(pattern, DateTime.Today),
                out string prefix,
                out int width,
                out string suffix);
            int floor = 1;
            // Start text is a positive int: invalid or zero start would number from 1 and collide with existing or skip the configured floor.
            if (int.TryParse((startText ?? "").Trim(), out int start) && start > 0)
                floor = start;

            var used = new List<int>();
            // record is any row whose stored number may occupy this pattern's sequence.
            foreach (var record in ReadAllRecords(baseName))
            {
                // Stored value matches prefix+digits+suffix: only count numbers from this pattern.
                if (TryReadPatternNumber(GetRecord(record, column), prefix, suffix, out int n))
                    used.Add(n);
            }

            int next = NextSequenceNumber(used, floor);
            string digits = next.ToString().PadLeft(width, '0');
            return prefix + digits + suffix;
        }

        /// <summary>
        /// Lowest unused integer at or above <paramref name="floor"/> when reuse is on;
        /// otherwise one higher than the largest used value.
        /// </summary>
        private static int NextSequenceNumber(IEnumerable<int> usedNumbers, int floor)
        {
            // Floor is 0 or negative: sequence numbers should start at 1.
            if (floor < 1)
                floor = 1;

            var used = new HashSet<int>();
            int max = floor - 1;
            foreach (var n in usedNumbers)
            {
                // This used number is the largest so far: the reuse-off path needs max+1.
                if (n > max)
                    max = n;
                // Used number is in the reusable range: numbers below floor are not holes to fill.
                if (n >= floor)
                    used.Add(n);
            }

            // Reuse-missing is off: always allocate max+1 so deleted numbers stay retired.
            if (!AppState.ReuseMissingNumbers)
                return max + 1;

            int next = floor;
            while (used.Contains(next))
                next++;
            return next;
        }

        /// <summary>Replace yyyy, yy, mm, and dd (any case) with parts of <paramref name="date"/>.</summary>
        private static string ExpandDateTokens(string pattern, DateTime date)
        {
            // Pattern is null or empty: nothing to expand.
            if (string.IsNullOrEmpty(pattern))
                return "";

            var built = new System.Text.StringBuilder(pattern.Length + 4);
            int i = 0;
            while (i < pattern.Length)
            {
                // Four-digit year token at this index: replace with today's year; must check yyyy before yy.
                if (TokenAt(pattern, i, "yyyy"))
                {
                    built.Append(date.ToString("yyyy"));
                    i += 4;
                    continue;
                }

                // Two-digit year token: CRCyy patterns need the 2-digit year.
                if (TokenAt(pattern, i, "yy"))
                {
                    built.Append(date.ToString("yy"));
                    i += 2;
                    continue;
                }

                // Month token: mm in the pattern is a date part, not literal letters.
                if (TokenAt(pattern, i, "mm"))
                {
                    built.Append(date.ToString("MM"));
                    i += 2;
                    continue;
                }

                // Day token: same for day.
                if (TokenAt(pattern, i, "dd"))
                {
                    built.Append(date.ToString("dd"));
                    i += 2;
                    continue;
                }

                built.Append(pattern[i]);
                i++;
            }

            return built.ToString();
        }

        /// <summary>True when <paramref name="token"/> occurs at <paramref name="index"/>, ignoring case.</summary>
        private static bool TokenAt(string pattern, int index, string token)
        {
            // Token would run past the end: string.Compare with a too-long length is invalid.
            if (index + token.Length > pattern.Length)
                return false;

            return string.Compare(
                pattern, index, token, 0, token.Length, StringComparison.OrdinalIgnoreCase) == 0;
        }

        /// <summary>Split a pattern into prefix, hash-run width, and suffix around the last # sequence.</summary>
        private static void ParseHashPattern(string pattern, out string prefix, out int width, out string suffix)
        {
            int hashEnd = pattern.LastIndexOf('#');
            // Pattern has no # placeholders: treat the whole pattern as prefix and default width 4 so numbering still works.
            if (hashEnd < 0)
            {
                prefix = pattern;
                width = 4;
                suffix = "";
                return;
            }

            int hashStart = hashEnd;
            while (hashStart > 0 && pattern[hashStart - 1] == '#')
                hashStart--;

            prefix = pattern[..hashStart];
            width = Math.Max(1, hashEnd - hashStart + 1);
            suffix = pattern[(hashEnd + 1)..];
        }

        /// <summary>Read the running number from a stored value that matches prefix + digits + suffix.</summary>
        private static bool TryReadPatternNumber(string value, string prefix, string suffix, out int number)
        {
            number = 0;
            value = (value ?? "").Trim();
            // Stored value is blank: cannot parse a number from empty.
            if (value.Length == 0)
                return false;

            // Value does not start with this pattern's prefix: other number formats would be misread as this sequence.
            if (prefix.Length > 0 &&
                !value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return false;
            // Value does not end with this pattern's suffix: skip unrelated numbers.
            if (suffix.Length > 0 &&
                !value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return false;

            int start = prefix.Length;
            int end = value.Length - suffix.Length;
            // Nothing left between prefix and suffix: TryParse of an empty or inverted slice would fail.
            if (end <= start)
                return false;

            string digits = value[start..end];
            return int.TryParse(digits, out number);
        }

        /// <summary>Insert a named row, throwing when access denies the write.</summary>
        public static void AppendNamedRow(string baseName, Dictionary<string, string> values)
        {
            // Insert outcome; denied writes must throw so callers do not think the row was saved.
            var result = MutateInsert(baseName, values);
            // Insert was denied: throw so callers do not think the row was saved.
            if (!result.Ok)
                throw new InvalidOperationException(result.Message);
            NotifyDataChanged();
        }

        /// <summary>Insert a row as Live or Waiting for add, and queue pending review when required.</summary>
        public static MutateResult MutateInsert(string baseName, Dictionary<string, string> values)
        {
            var gate = GateWrite(baseName, "add", values, null);
            // View-only or blocked company: do not insert then fail; return deny first.
            if (!gate.Ok)
                return gate;

            values[RecordStatus] = gate.Queued ? RecordWaitingAdd : RecordLive;
            SqliteInventory.Insert(baseName, values);
            // Confirm mode queued this add: pending_changes must get a row so reviewers can accept it.
            if (gate.Queued)
                QueuePending(baseName, "add", values, null);
            NotifyDataChanged();
            return gate.Queued ? MutateResult.QueuedForReview() : MutateResult.Saved();
        }

        /// <summary>Update the matching row as Live or Waiting for edit, queuing review when required.</summary>
        public static MutateResult MutateUpdate(
            string baseName,
            Func<Dictionary<string, string>, bool> match,
            Dictionary<string, string> values)
        {
            Dictionary<string, string>? before = null;
            // record is a candidate before-image for the row being edited.
            foreach (var record in ReadAllRecords(baseName))
            {
                // This row is not the one being edited: keep looking for the before-image.
                if (!match(record))
                    continue;
                before = record;
                break;
            }

            var gate = GateWrite(baseName, "edit", values, before);
            // Write denied: do not update.
            if (!gate.Ok)
                return gate;

            values[RecordStatus] = gate.Queued ? RecordWaitingEdit : RecordLive;
            bool updated = ReplaceMatchingRowRaw(baseName, match, values);
            // No row matched: tell the caller instead of claiming saved.
            if (!updated)
                return MutateResult.Deny("Could not find that record to update.");
            // Confirm mode: queue the edit for review.
            if (gate.Queued)
                QueuePending(baseName, "edit", values, before);
            NotifyDataChanged();
            return gate.Queued ? MutateResult.QueuedForReview() : MutateResult.Saved();
        }

        /// <summary>Delete every sales line on this SO # (or the same customer PO when SO # is blank).</summary>
        public static MutateResult DeleteSalesOrder(Dictionary<string, string> record)
        {
            string so = GetRecord(record, "SO #").Trim();
            string po = SalePo(record);
            var doomed = new List<Dictionary<string, string>>();
            foreach (var row in ReadAllRecords(Sales))
            {
                string rowSo = GetRecord(row, "SO #").Trim();
                if (so.Length > 0)
                {
                    if (rowSo.Equals(so, StringComparison.OrdinalIgnoreCase))
                        doomed.Add(row);
                    continue;
                }

                if (rowSo.Length == 0 &&
                    po.Length > 0 &&
                    SalePo(row).Equals(po, StringComparison.OrdinalIgnoreCase))
                    doomed.Add(row);
            }

            if (doomed.Count == 0)
                doomed.Add(record);

            MutateResult last = MutateResult.Saved();
            foreach (var row in doomed)
            {
                last = MutateDelete(Sales, row);
                if (!last.Ok)
                    return last;
            }

            if (so.Length > 0)
                DeleteStoredPdf(PdfKindSalesOrder, so);
            if (po.Length > 0)
                DeleteStoredPdf(PdfKindSale, po);
            return last;
        }

        /// <summary>Mark Waiting for delete and queue Review. Accept removes the row.</summary>
        public static MutateResult MutateDelete(string baseName, Dictionary<string, string> record)
        {
            var gate = GateWrite(baseName, "delete", record, record);
            // Write denied: do not delete.
            if (!gate.Ok)
                return gate;

            var identity = IdentityOf(baseName, record);
            bool found = false;
            foreach (var (id, map) in SqliteInventory.ReadWithIdsUnrestricted(baseName))
            {
                // This row is not the identity being deleted: skip other rows.
                if (!MatchesIdentity(identity, map))
                    continue;
                found = true;
                // Confirm mode: mark Waiting for delete instead of removing the row.
                if (gate.Queued)
                {
                    var before = new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase);
                    map[RecordStatus] = RecordWaitingDelete;
                    SqliteInventory.UpdateById(baseName, id, map);
                    QueuePending(baseName, "delete", before, before, id);
                }
                // Auto write mode: delete immediately; leaving the row would keep it live.
                else
                {
                    SqliteInventory.DeleteById(baseName, id);
                }

                break;
            }

            // Identity never matched: report missing rather than claiming deleted.
            if (!found)
                return MutateResult.Deny("Could not find that record to delete.");
            // The invoice is actually gone (not waiting in Review): drop its payment matches
            // and put the sales order back to Ready to Invoice.
            if (!gate.Queued &&
                baseName.Equals(Invoices, StringComparison.OrdinalIgnoreCase))
            {
                ReleaseInvoicePayments(GetRecord(record, "Invoice #"));
                ReopenSalesOrderFromInvoice(record);
            }
            NotifyDataChanged();
            return gate.Queued ? MutateResult.QueuedForReview() : MutateResult.Saved();
        }

        /// <summary>Deny view-only or blocked-company writes; Confirm returns queued instead of saved.</summary>
        private static MutateResult GateWrite(
            string baseName,
            string action,
            Dictionary<string, string> after,
            Dictionary<string, string>? before)
        {
            // The row's company is blocked for this user: prevent working around the block via edit/delete.
            if (DataAccess.IsCompanyBlocked(after) || DataAccess.IsCompanyBlocked(before))
                return MutateResult.Deny("You cannot work with that company.");

            // Purchases and sales: table access can add/edit immediately; deletes wait for an administrator.
            if (DataAccess.IsTradeTable(baseName))
            {
                if (!DataAccess.CanReadTable(baseName))
                    return MutateResult.Deny("You do not have access to that data.");
                if (action.Equals("delete", StringComparison.OrdinalIgnoreCase) && !DataAccess.ApplyingReview)
                    return new MutateResult
                    {
                        Ok = true,
                        Queued = true,
                        Message = "Delete submitted for administrator review."
                    };
                return MutateResult.Saved();
            }

            // This account is view-only for the table: block the write.
            if (DataAccess.WriteMode(baseName) == DataWriteMode.View)
                return MutateResult.Deny("This account can only view that table.");

            // Every delete waits in Review until it is accepted.
            if (action.Equals("delete", StringComparison.OrdinalIgnoreCase) && !DataAccess.ApplyingReview)
                return MutateResult.QueuedForReview();

            // Customers, vendors, and items wait in Review before they go live.
            if (DataAccess.IsCatalogTable(baseName) && !DataAccess.ApplyingReview)
                return MutateResult.QueuedForReview();

            // Invoice edits wait in Review; creating an invoice still follows write mode.
            if (DataAccess.IsInvoiceTable(baseName) &&
                action.Equals("edit", StringComparison.OrdinalIgnoreCase) &&
                !DataAccess.ApplyingReview)
                return MutateResult.QueuedForReview();

            // Confirm mode: queue instead of saving live.
            if (DataAccess.WriteMode(baseName) == DataWriteMode.Confirm)
                return MutateResult.QueuedForReview();
            return MutateResult.Saved();
        }

        /// <summary>Insert a pending_changes row so a reviewer can accept or reject this write.</summary>
        private static void QueuePending(
            string baseName,
            string action,
            Dictionary<string, string> after,
            Dictionary<string, string>? before,
            long rowId = 0)
        {
            string name = after.TryGetValue("Name", out var n) ? n :
                after.TryGetValue("Vendor", out n) ? n :
                after.TryGetValue("Customer", out n) ? n :
                after.TryGetValue("PO #", out n) ? n :
                after.TryGetValue("Code", out n) ? n : "";
            string summary = action + " · " + baseName + (name.Length > 0 ? " · " + name : "");
            SqliteInventory.EnsureColumns(PendingChanges, PendingRowIdColumn);
            SqliteInventory.Insert(PendingChanges, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Table"] = baseName,
                ["Action"] = action,
                ["Summary"] = summary,
                ["Match Json"] = JsonSerializer.Serialize(IdentityOf(baseName, before ?? after)),
                ["Before Json"] = before == null ? "" : JsonSerializer.Serialize(before),
                ["After Json"] = action == "delete" ? "" : JsonSerializer.Serialize(after),
                [PendingRowIdColumn] = rowId > 0 ? rowId.ToString() : "",
                ["Requested By"] = AppState.CurrentUsername,
                ["Requested At"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                ["Status"] = "pending"
            });
        }

        /// <summary>Natural key for a row (PO+item, Code, Invoice #, …) used to match pending changes.</summary>
        public static Dictionary<string, string> IdentityOf(
            string baseName,
            Dictionary<string, string> record)
        {
            string[] keys = baseName switch
            {
                PurchaseSales => new[] { "PO #", "Item Code" },
                Sales => new[] { "PO #", "Item Code", "Invoice #" },
                Customers or Vendors or ItemCodes => new[] { "Code" },
                Invoices => new[] { "Invoice #" },
                Debits => new[] { "Debit #" },
                Credits => new[] { "Credit #" },
                _ => Array.Empty<string>()
            };
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // Table has no dedicated identity columns: fall back to the whole row so pending match still works (bank txns etc.).
            if (keys.Length == 0)
            {
                foreach (var pair in record)
                    map[pair.Key] = pair.Value ?? "";
                return map;
            }

            // key is one identity column name for this table (PO #, Item Code, Invoice #, …).
            foreach (var key in keys)
                map[key] = GetRecord(record, key);
            return map;
        }

        /// <summary>True when every identity field matches the row (case-insensitive).</summary>
        public static bool MatchesIdentity(
            Dictionary<string, string> identity,
            Dictionary<string, string> record)
        {
            foreach (var pair in identity)
            {
                // This identity field does not match: all fields must match; one miss means a different row.
                if (!GetRecord(record, pair.Key).Equals(pair.Value ?? "", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            return identity.Count > 0;
        }

        /// <summary>Apply a pending add/edit/delete as Live, skipping the confirm queue, then mark it accepted.</summary>
        public static bool AcceptPending(Dictionary<string, string> pending)
        {
            pending = ReloadPending(pending) ?? pending;
            string table = GetRecord(pending, "Table");
            string action = GetRecord(pending, "Action");
            var after = ParseJsonMap(GetRecord(pending, "After Json"));
            var before = ParseJsonMap(GetRecord(pending, "Before Json"));
            var match = ParseJsonMap(GetRecord(pending, "Match Json"));
            DataAccess.ApplyingReview = true;
            try
            {
                // Pending is an add or edit: write After Json as Live; delete is handled separately.
                if (action.Equals("add", StringComparison.OrdinalIgnoreCase) ||
                    action.Equals("edit", StringComparison.OrdinalIgnoreCase))
                {
                    after[RecordStatus] = RecordLive;
                    ReplaceMatchingRowRaw(
                        table,
                        row => MatchesPendingTarget(table, match, before, after, row),
                        after,
                        unrestricted: true);
                    // Issued invoice is now live: close the sales order even when create waited in Review.
                    if (table.Equals(Invoices, StringComparison.OrdinalIgnoreCase))
                    {
                        CloseSalesOrderFromInvoice(after);
                        ForgetInvoicePdfBackup(GetRecord(before, "Invoice #"));
                        ForgetInvoicePdfBackup(GetRecord(after, "Invoice #"));
                        ForgetInvoicePdfBackup(GetRecord(match, "Invoice #"));
                    }
                }
                // Pending is a delete: remove the live row now that review accepted it.
                else if (action.Equals("delete", StringComparison.OrdinalIgnoreCase))
                {
                    // Invoice is gone: unmatch its bank lines before the row disappears,
                    // and put the sales order back to Ready to Invoice.
                    if (table.Equals(Invoices, StringComparison.OrdinalIgnoreCase))
                    {
                        string number = GetRecord(before, "Invoice #").Trim();
                        if (number.Length == 0)
                            number = GetRecord(match, "Invoice #").Trim();
                        ReleaseInvoicePayments(number);
                        var source = before.Count > 0 ? before : match;
                        ReopenSalesOrderFromInvoice(source);
                        DeleteStoredPdf(PdfKindInvoice, number);
                        ForgetInvoicePdfBackup(number);
                    }

                    long rowId = PendingStoredRowId(pending);
                    bool deleted = rowId > 0 && SqliteInventory.DeleteById(table, rowId);
                    if (!deleted)
                    {
                        foreach (var (id, map) in SqliteInventory.ReadWithIdsUnrestricted(table))
                        {
                            // This row is not the pending match: do not delete the wrong row.
                            if (!MatchesPendingTarget(table, match, before, after, map))
                                continue;
                            SqliteInventory.DeleteById(table, id);
                            break;
                        }
                    }
                }
            }
            finally
            {
                DataAccess.ApplyingReview = false;
            }

            return MarkPending(pending, "accepted");
        }

        /// <summary>Undo a queued add/edit/delete and mark the pending row rejected.</summary>
        public static bool RejectPending(Dictionary<string, string> pending)
        {
            pending = ReloadPending(pending) ?? pending;
            string table = GetRecord(pending, "Table");
            string action = GetRecord(pending, "Action");
            var before = ParseJsonMap(GetRecord(pending, "Before Json"));
            var after = ParseJsonMap(GetRecord(pending, "After Json"));
            var match = ParseJsonMap(GetRecord(pending, "Match Json"));
            DataAccess.ApplyingReview = true;
            try
            {
                // Rejecting a queued add: remove the waiting-add row so it does not stay in the table.
                if (action.Equals("add", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var (id, map) in SqliteInventory.ReadWithIdsUnrestricted(table))
                    {
                        // This row is not the pending match: do not delete the wrong waiting-add row.
                        if (!MatchesPendingTarget(table, match, before, after, map))
                            continue;
                        SqliteInventory.DeleteById(table, id);
                        break;
                    }
                    DiscardInvoicePdfs(table, after, match);
                }
                // Rejecting a queued edit: restore Before Json as Live so the edit is undone.
                else if (action.Equals("edit", StringComparison.OrdinalIgnoreCase))
                {
                    before[RecordStatus] = RecordLive;
                    ReplaceMatchingRowRaw(
                        table,
                        row => MatchesPendingTarget(table, match, before, after, row),
                        before,
                        unrestricted: true);
                    RestoreInvoicePdfAfterReject(table, before, after);
                }
                // Rejecting a queued delete: clear Waiting for delete so the row stays live.
                else if (action.Equals("delete", StringComparison.OrdinalIgnoreCase))
                    RestoreRejectedDelete(table, pending, match, before, after);
            }
            finally
            {
                DataAccess.ApplyingReview = false;
            }

            return MarkPending(pending, "rejected");
        }

        /// <summary>Put the stored invoice PDF back to Before Json after a rejected edit.</summary>
        private static void RestoreInvoicePdfAfterReject(
            string table,
            Dictionary<string, string> before,
            Dictionary<string, string> after)
        {
            if (!table.Equals(Invoices, StringComparison.OrdinalIgnoreCase))
                return;
            string oldNumber = GetRecord(before, "Invoice #").Trim();
            string newNumber = GetRecord(after, "Invoice #").Trim();
            if (newNumber.Length > 0 &&
                !newNumber.Equals(oldNumber, StringComparison.OrdinalIgnoreCase))
            {
                DeleteStoredPdf(PdfKindInvoice, newNumber);
                ForgetInvoicePdfBackup(newNumber);
            }

            if (RestoreInvoicePdfBackup(oldNumber))
                return;

            if (!TryInvoiceDraft(before, out var draft) || draft.Lines.Count == 0)
                return;
            if (draft.InvoiceNumber.Length == 0)
                draft.InvoiceNumber = oldNumber;
            try
            {
                InvoiceDocument.Save(draft);
            }
            catch
            {
            }
        }

        /// <summary>Drop stored invoice PDFs when a queued add is rejected.</summary>
        private static void DiscardInvoicePdfs(
            string table,
            Dictionary<string, string> after,
            Dictionary<string, string> match)
        {
            if (!table.Equals(Invoices, StringComparison.OrdinalIgnoreCase))
                return;
            string number = GetRecord(after, "Invoice #").Trim();
            if (number.Length == 0)
                number = GetRecord(match, "Invoice #").Trim();
            DeleteStoredPdf(PdfKindInvoice, number);
            ForgetInvoicePdfBackup(number);
        }

        /// <summary>True when this live row is the pending add/edit/delete, even if identity columns changed.</summary>
        private static bool MatchesPendingTarget(
            string table,
            Dictionary<string, string> match,
            Dictionary<string, string> before,
            Dictionary<string, string> after,
            Dictionary<string, string> row)
        {
            if (match.Count > 0 && MatchesIdentity(match, row))
                return true;
            if (after.Count > 0 && MatchesIdentity(IdentityOf(table, after), row))
                return true;
            if (before.Count > 0 && MatchesIdentity(IdentityOf(table, before), row))
                return true;
            return false;
        }

        /// <summary>SQLite id stored on the pending row so hosted review can restore a hidden waiting-delete.</summary>
        private static long PendingStoredRowId(Dictionary<string, string> pending)
        {
            return long.TryParse(GetRecord(pending, PendingRowIdColumn), out long id) ? id : 0;
        }

        /// <summary>
        /// Put a rejected delete back to Live. Hosted reads hide purchase/sales waiting-deletes,
        /// so fall back to the stored row id, then re-insert Before Json if the row is gone.
        /// </summary>
        private static void RestoreRejectedDelete(
            string table,
            Dictionary<string, string> pending,
            Dictionary<string, string> match,
            Dictionary<string, string> before,
            Dictionary<string, string> after)
        {
            foreach (var (id, map) in SqliteInventory.ReadWithIdsUnrestricted(table))
            {
                // This row is not the pending match: do not restore the wrong row.
                if (!MatchesPendingTarget(table, match, before, after, map))
                    continue;
                map[RecordStatus] = RecordLive;
                SqliteInventory.UpdateById(table, id, map);
                return;
            }

            var restored = new Dictionary<string, string>(before, StringComparer.OrdinalIgnoreCase);
            restored[RecordStatus] = RecordLive;
            long rowId = PendingStoredRowId(pending);
            // Hosted table.readIds omitted the waiting-delete row: update that id directly.
            if (rowId > 0 && restored.Count > 1 && SqliteInventory.UpdateById(table, rowId, restored))
                return;
            // Row is gone (already deleted, or an older pending without a stored id): put Before Json back as Live.
            if (restored.Count > 1)
                SqliteInventory.Insert(table, restored);
        }

        /// <summary>Re-read the pending_changes row so Before/After Json are complete for accept/reject.</summary>
        private static Dictionary<string, string>? ReloadPending(Dictionary<string, string> pending)
        {
            string table = GetRecord(pending, "Table");
            string action = GetRecord(pending, "Action");
            string requestedAt = GetRecord(pending, "Requested At");
            string by = GetRecord(pending, "Requested By");
            string matchJson = GetRecord(pending, "Match Json");
            string summary = GetRecord(pending, "Summary");
            foreach (var (_, map) in SqliteInventory.ReadWithIdsUnrestricted(PendingChanges))
            {
                if (!GetRecord(map, "Status").Equals("pending", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!GetRecord(map, "Table").Equals(table, StringComparison.OrdinalIgnoreCase) ||
                    !GetRecord(map, "Action").Equals(action, StringComparison.OrdinalIgnoreCase) ||
                    !GetRecord(map, "Requested By").Equals(by, StringComparison.OrdinalIgnoreCase) ||
                    !GetRecord(map, "Requested At").Equals(requestedAt, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (matchJson.Length > 0 &&
                    !GetRecord(map, "Match Json").Equals(matchJson, StringComparison.Ordinal))
                    continue;
                if (matchJson.Length == 0 &&
                    !GetRecord(map, "Summary").Equals(summary, StringComparison.OrdinalIgnoreCase))
                    continue;
                return map;
            }

            return null;
        }

        /// <summary>Accept or reject every pending row in a PO/SO group (or a single ungrouped request).</summary>
        public static bool ReviewPendingGroup(IReadOnlyList<Dictionary<string, string>> members, bool accept)
        {
            bool ok = true;
            foreach (var pending in members)
            {
                if (!(accept ? AcceptPending(pending) : RejectPending(pending)))
                    ok = false;
            }

            return ok;
        }

        /// <summary>
        /// Collapse purchase/sales pending rows that share a PO or SO into one review group.
        /// Other tables stay one request per row.
        /// </summary>
        public static List<List<Dictionary<string, string>>> GroupPendingReviews(
            IEnumerable<Dictionary<string, string>> pending)
        {
            var groups = new List<List<Dictionary<string, string>>>();
            var index = new Dictionary<string, List<Dictionary<string, string>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var record in pending)
            {
                string key = PendingGroupKey(record);
                if (key.Length == 0)
                {
                    groups.Add(new List<Dictionary<string, string>> { record });
                    continue;
                }

                if (!index.TryGetValue(key, out var list))
                {
                    list = new List<Dictionary<string, string>>();
                    index[key] = list;
                    groups.Add(list);
                }

                list.Add(record);
            }

            return groups;
        }

        /// <summary>Review-grid summary: who/what, then field changes as old → new.</summary>
        public static string PendingGroupSummary(IReadOnlyList<Dictionary<string, string>> members)
        {
            if (members.Count == 0)
                return "";
            string action = GetRecord(members[0], "Action");
            string label = PendingOrderLabel(members);
            var parts = new List<string>();
            if (action.Length > 0)
                parts.Add(action);
            if (label.Length > 0)
                parts.Add(label);
            if (members.Count > 1)
                parts.Add(members.Count + " lines");
            string diffs = PendingValueDiffs(members);
            if (diffs.Length > 0)
                parts.Add(diffs);
            return string.Join(" · ", parts);
        }

        /// <summary>PO / SO / name label for a pending group.</summary>
        private static string PendingOrderLabel(IReadOnlyList<Dictionary<string, string>> members)
        {
            var body = PendingBody(members[0]);
            string table = GetRecord(members[0], "Table");
            if (table.Equals(Sales, StringComparison.OrdinalIgnoreCase))
            {
                string so = GetRecord(body, "SO #").Trim();
                return so.Length > 0 ? "sales order " + so : "sales order";
            }

            if (table.Equals(PurchaseSales, StringComparison.OrdinalIgnoreCase))
            {
                string po = GetRecord(body, "PO #").Trim();
                return po.Length > 0 ? "purchase order " + po : "purchase order";
            }

            if (table.Equals(Invoices, StringComparison.OrdinalIgnoreCase))
            {
                string invoice = GetRecord(body, "Invoice #").Trim();
                return invoice.Length > 0 ? "invoice " + invoice : "invoice";
            }

            string name = GetRecordAny(body, "Name", "Code", "Vendor", "Customer");
            return name;
        }

        /// <summary>Changed fields as old → new (add uses blank → new, delete uses old → blank).</summary>
        private static string PendingValueDiffs(IReadOnlyList<Dictionary<string, string>> members)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var chunks = new List<string>();
            foreach (var pending in members)
            {
                string action = GetRecord(pending, "Action");
                var before = ParseJsonMap(GetRecord(pending, "Before Json"));
                var after = ParseJsonMap(GetRecord(pending, "After Json"));
                IEnumerable<string> keys = after.Keys.Concat(before.Keys).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (string key in keys)
                {
                    if (SkipPendingDiffField(key))
                        continue;
                    string oldVal = DisplayPendingValue(key, GetRecord(before, key));
                    string newVal = DisplayPendingValue(key, GetRecord(after, key));
                    if (action.Equals("add", StringComparison.OrdinalIgnoreCase))
                        oldVal = "(blank)";
                    else if (action.Equals("delete", StringComparison.OrdinalIgnoreCase))
                        newVal = "(blank)";
                    if (string.Equals(oldVal, newVal, StringComparison.Ordinal))
                        continue;
                    string piece = key + ": " + oldVal + " → " + newVal;
                    if (!seen.Add(piece))
                        continue;
                    chunks.Add(piece);
                    if (chunks.Count >= 8)
                        return string.Join("; ", chunks) + "; …";
                }
            }

            return string.Join("; ", chunks);
        }

        private static bool SkipPendingDiffField(string key)
        {
            if (key.Equals(RecordStatus, StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Notes", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Description", StringComparison.OrdinalIgnoreCase))
                return true;
            if (key.Equals(InvoiceLinesColumn, StringComparison.OrdinalIgnoreCase) ||
                key.Equals(OtherChargesColumn, StringComparison.OrdinalIgnoreCase))
                return false;
            if (key.Equals(BankFeed.AllocationsColumn, StringComparison.OrdinalIgnoreCase))
                return true;
            return key.Contains("Json", StringComparison.OrdinalIgnoreCase);
        }

        private static string DisplayPendingValue(string key, string value)
        {
            value = (value ?? "").Trim();
            if (value.Length == 0)
                return "(blank)";
            if (key.Equals(AccountNumber, StringComparison.OrdinalIgnoreCase))
                return MaskAccountNumber(value);
            if (key.Equals(InvoiceLinesColumn, StringComparison.OrdinalIgnoreCase))
                value = FormatInvoiceLines(value);
            if (key.Equals(OtherChargesColumn, StringComparison.OrdinalIgnoreCase))
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OtherChargesColumn] = value
                };
                string shown = OtherChargesDisplay(map);
                if (shown.Length > 0)
                    value = shown;
            }
            if (value.Length > 40)
                return value[..37] + "…";
            return value;
        }

        /// <summary>Window title for a Review details popup.</summary>
        public static string PendingReviewTitle(IReadOnlyList<Dictionary<string, string>> members)
        {
            if (members.Count == 0)
                return "Pending change";
            string action = GetRecord(members[0], "Action");
            string table = PendingReviewTableTitle(GetRecord(members[0], "Table"));
            string label = PendingOrderLabel(members);
            var parts = new List<string>();
            if (action.Length > 0)
                parts.Add(char.ToUpperInvariant(action[0]) + action[1..].ToLowerInvariant());
            if (table.Length > 0)
                parts.Add(table);
            if (label.Length > 0)
                parts.Add(label);
            return parts.Count == 0 ? "Pending change" : string.Join("  ·  ", parts);
        }

        /// <summary>Subtitle for a Review details popup (who requested, and when).</summary>
        public static string PendingReviewSubtitle(IReadOnlyList<Dictionary<string, string>> members)
        {
            if (members.Count == 0)
                return "Pending change";
            string by = GetRecord(members[0], "Requested By");
            string at = GetRecord(members[0], "Requested At");
            string action = GetRecord(members[0], "Action");
            int lines = members.Count;
            var parts = new List<string>();
            if (action.Length > 0)
                parts.Add(action);
            if (lines > 1)
                parts.Add(lines + " lines");
            if (by.Length > 0)
                parts.Add(by);
            if (at.Length > 0)
                parts.Add(at);
            return parts.Count == 0 ? "Pending change" : string.Join("  ·  ", parts);
        }

        /// <summary>Field rows for Review details. Changed fields are old → new.</summary>
        public static List<(string Label, string Value, bool Changed)> PendingReviewFields(
            Dictionary<string, string> pending)
        {
            string table = GetRecord(pending, "Table");
            string action = GetRecord(pending, "Action");
            var before = ParseJsonMap(GetRecord(pending, "Before Json"));
            var after = ParseJsonMap(GetRecord(pending, "After Json"));
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in before.Keys)
                keys.Add(key);
            foreach (string key in after.Keys)
                keys.Add(key);

            string[] prefer = PendingFieldOrder(table);
            var ordered = new List<string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in prefer)
            {
                if (!keys.Contains(key) || !used.Add(key))
                    continue;
                ordered.Add(key);
            }

            foreach (string key in keys)
            {
                if (!used.Add(key))
                    continue;
                ordered.Add(key);
            }

            var list = new List<(string Label, string Value, bool Changed)>();
            foreach (string key in ordered)
            {
                if (SkipReviewDetailField(key))
                    continue;
                string oldVal = FormatReviewValue(table, key, GetRecord(before, key));
                string newVal = FormatReviewValue(table, key, GetRecord(after, key));
                if (action.Equals("add", StringComparison.OrdinalIgnoreCase) && oldVal.Length == 0)
                    oldVal = "";
                if (action.Equals("delete", StringComparison.OrdinalIgnoreCase) && newVal.Length == 0)
                    newVal = "";
                bool changed = !string.Equals(oldVal, newVal, StringComparison.Ordinal);
                if (!changed && oldVal.Length == 0 && newVal.Length == 0)
                    continue;
                string label = DisplayColumnHeader(table, Array.Empty<string>(), key);
                string value;
                if (changed)
                {
                    string left = oldVal.Length == 0 ? "(blank)" : oldVal;
                    string right = newVal.Length == 0 ? "(blank)" : newVal;
                    value = left + " → " + right;
                }
                else
                    value = newVal.Length > 0 ? newVal : oldVal;
                list.Add((label, value, changed));
            }

            return list;
        }

        private static string PendingReviewTableTitle(string table)
        {
            if (table.Equals(Sales, StringComparison.OrdinalIgnoreCase))
                return "Sale";
            if (table.Equals(PurchaseSales, StringComparison.OrdinalIgnoreCase))
                return "Purchase";
            if (table.Equals(Customers, StringComparison.OrdinalIgnoreCase))
                return "Customer";
            if (table.Equals(Vendors, StringComparison.OrdinalIgnoreCase))
                return "Vendor";
            if (table.Equals(ItemCodes, StringComparison.OrdinalIgnoreCase))
                return "Inventory";
            if (table.Equals(Invoices, StringComparison.OrdinalIgnoreCase))
                return "Invoice";
            return table.Replace('_', ' ');
        }

        private static string[] PendingFieldOrder(string table)
        {
            if (table.Equals(ItemCodes, StringComparison.OrdinalIgnoreCase))
                return new[]
                {
                    "Code", "Description", "Species", "COO", "Pack Size", "Scientific Name",
                    ItemConditionColumn, "Farmed / Wild", "Proc Country", MinimumProfitColumn
                };
            if (table.Equals(Customers, StringComparison.OrdinalIgnoreCase))
                return new[]
                {
                    "Code", "Name", "Company", "Phone", "Email", "Contact Name", "Terms",
                    "Credit Limit", "Current Balance", "Established", "Address",
                    RoutingNumber, AccountNumber, "Description", "Notes"
                };
            if (table.Equals(Vendors, StringComparison.OrdinalIgnoreCase))
                return new[]
                {
                    "Code", "Name", "Company", "Phone", "Contact Name", "Type", "Terms",
                    "Current Balance", "Finalized", RoutingNumber, AccountNumber, "Description", "Notes"
                };
            if (table.Equals(PurchaseSales, StringComparison.OrdinalIgnoreCase))
                return new[]
                {
                    "PO #", "Vendor Code", "Vendor", "Item Code", "Description", "COO",
                    SaleByDateColumn, "Pack Size", "CS", "Volume", "Price Paid / LB", "Location",
                    "Agreement Date", "Ship Date", "Arrival Date", "Status",
                    FreightCompanyColumn, FreightTermsColumn, OtherChargesColumn
                };
            if (table.Equals(Sales, StringComparison.OrdinalIgnoreCase))
                return new[]
                {
                    "SO #", "PO #", "Invoice #", "Customer Code", "Customer", "Item Code", "Description",
                    "COO", "Pack Size", "CS", "Volume", "Sell Price / LB", "Amount", "Ship Date", "Status",
                    FreightCompanyColumn, FreightTermsColumn, PaymentTermColumn,
                    "Overhead / LB", "Freight / LB", OtherChargesColumn
                };
            if (table.Equals(Invoices, StringComparison.OrdinalIgnoreCase))
                return new[]
                {
                    "Invoice #", InvoiceTypeColumn, "SO #", "PO #", "Customer Code", "Customer",
                    "Vendor Code", "Vendor", "Invoice Date", "Ship Date", "Due Date", "Amount",
                    "Terms", "Sold To", "Ship To", "Discount", "Freight", FreightCompanyColumn,
                    "Tax", InvoiceTaxModeColumn, InvoiceLinesColumn
                };
            return Array.Empty<string>();
        }

        private static bool SkipReviewDetailField(string key)
        {
            if (key.Equals(RecordStatus, StringComparison.OrdinalIgnoreCase))
                return true;
            if (key.Equals(InvoiceLinesColumn, StringComparison.OrdinalIgnoreCase) ||
                key.Equals(OtherChargesColumn, StringComparison.OrdinalIgnoreCase))
                return false;
            if (key.Equals(BankFeed.AllocationsColumn, StringComparison.OrdinalIgnoreCase))
                return true;
            return key.Contains("Json", StringComparison.OrdinalIgnoreCase);
        }

        private static string FormatReviewValue(string table, string key, string value)
        {
            value = (value ?? "").Trim();
            if (value.Length == 0)
                return "";
            if (key.Equals(AccountNumber, StringComparison.OrdinalIgnoreCase))
                return MaskAccountNumber(value);
            if (key.Contains("Date", StringComparison.OrdinalIgnoreCase) &&
                NumericDateBox.TryParseCell(value, out var date))
                return date.ToString("MM/dd/yyyy");
            if (table.Equals(ItemCodes, StringComparison.OrdinalIgnoreCase) &&
                key.Equals(ItemConditionColumn, StringComparison.OrdinalIgnoreCase))
                return NormalizeItemCondition(value);
            if (key.Equals(InvoiceLinesColumn, StringComparison.OrdinalIgnoreCase))
                return FormatInvoiceLines(value);
            if (key.Equals(OtherChargesColumn, StringComparison.OrdinalIgnoreCase))
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [OtherChargesColumn] = value
                };
                return OtherChargesDisplay(map);
            }
            return value;
        }

        /// <summary>Product lines from Lines Json, for Review old → new without dumping the snapshot.</summary>
        private static string FormatInvoiceLines(string json)
        {
            var draft = InvoiceDraft.FromJson(json);
            if (draft == null || draft.Lines.Count == 0)
                return "";
            return string.Join("; ", draft.Lines.Select(line =>
            {
                string item = line.ProductId.Trim();
                if (item.Length == 0)
                    item = line.Description.Trim();
                string qty = line.Weight.Trim();
                if (qty.Length == 0)
                    qty = line.Ordered.Trim();
                if (item.Length == 0)
                    return qty;
                return qty.Length > 0 ? item + " " + qty : item;
            }));
        }

        /// <summary>Line heading for one pending member on a multi-line Review popup.</summary>
        public static string PendingReviewLineTitle(Dictionary<string, string> pending)
        {
            var body = PendingBody(pending);
            string item = GetRecord(body, "Item Code").Trim();
            string description = GetRecord(body, "Description").Trim();
            if (item.Length > 0 && description.Length > 0)
                return item + "  ·  " + description;
            if (item.Length > 0)
                return item;
            if (description.Length > 0)
                return description;
            string code = GetRecord(body, "Code").Trim();
            return code.Length > 0 ? code : GetRecord(pending, "Summary");
        }

        /// <summary>Sample order row for details, from Before/After json on the pending request.</summary>
        public static Dictionary<string, string> PendingOrderSample(IReadOnlyList<Dictionary<string, string>> members)
        {
            if (members.Count == 0)
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var body = PendingBody(members[0]);
            return body.Count > 0 ? body : members[0];
        }

        private static string PendingGroupKey(Dictionary<string, string> pending)
        {
            string table = GetRecord(pending, "Table");
            string action = GetRecord(pending, "Action");
            var body = PendingBody(pending);
            if (table.Equals(Sales, StringComparison.OrdinalIgnoreCase))
            {
                string so = GetRecord(body, "SO #").Trim();
                if (so.Length == 0)
                    so = SalePo(body);
                if (so.Length == 0)
                    return "";
                return table + "|" + action + "|so|" + so;
            }

            if (table.Equals(PurchaseSales, StringComparison.OrdinalIgnoreCase))
            {
                string po = NormalizePo(GetRecord(body, "PO #"));
                if (po.Length == 0)
                    return "";
                return table + "|" + action + "|po|" + po;
            }

            return "";
        }

        private static Dictionary<string, string> PendingBody(Dictionary<string, string> pending)
        {
            var before = ParseJsonMap(GetRecord(pending, "Before Json"));
            if (before.Count > 0)
                return before;
            var after = ParseJsonMap(GetRecord(pending, "After Json"));
            if (after.Count > 0)
                return after;
            return ParseJsonMap(GetRecord(pending, "Match Json"));
        }

        /// <summary>Set Status/Reviewed By/At on the matching pending_changes row.</summary>
        private static bool MarkPending(Dictionary<string, string> pending, string status)
        {
            string requestedAt = GetRecord(pending, "Requested At");
            string by = GetRecord(pending, "Requested By");
            string table = GetRecord(pending, "Table");
            string action = GetRecord(pending, "Action");
            string matchJson = GetRecord(pending, "Match Json");
            string summary = GetRecord(pending, "Summary");
            bool ok = false;
            foreach (var (id, map) in SqliteInventory.ReadWithIdsUnrestricted(PendingChanges))
            {
                // This pending row is not the one just reviewed, or it is already decided: only the matching pending row should be marked.
                if (!GetRecord(map, "Status").Equals("pending", StringComparison.OrdinalIgnoreCase) ||
                    !GetRecord(map, "Requested By").Equals(by, StringComparison.OrdinalIgnoreCase) ||
                    !GetRecord(map, "Requested At").Equals(requestedAt, StringComparison.OrdinalIgnoreCase) ||
                    !GetRecord(map, "Table").Equals(table, StringComparison.OrdinalIgnoreCase) ||
                    !GetRecord(map, "Action").Equals(action, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (matchJson.Length > 0 &&
                    !GetRecord(map, "Match Json").Equals(matchJson, StringComparison.Ordinal) &&
                    !GetRecord(map, "Summary").Equals(summary, StringComparison.OrdinalIgnoreCase))
                    continue;

                map["Status"] = status;
                map["Reviewed By"] = AppState.CurrentUsername;
                map["Reviewed At"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                SqliteInventory.UpdateById(PendingChanges, id, map);
                ok = true;
                break;
            }

            // We updated a pending row: notify pages so pending lists refresh; skip notify if nothing matched.
            if (ok)
                NotifyDataChanged();
            return ok;
        }

        /// <summary>Deserialize a stored JSON object into a case-insensitive string map.</summary>
        private static Dictionary<string, string> ParseJsonMap(string json)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            json = (json ?? "").Trim();
            // JSON blob is blank: Parse would throw; delete pending has empty After Json.
            if (json.Length == 0)
                return map;
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var pair in doc.RootElement.EnumerateObject())
                    map[pair.Name] = pair.Value.GetString() ?? pair.Value.ToString();
            }
            // Malformed Match/Before/After Json must not crash review; return the empty map.
            catch
            {
            }

            return map;
        }

        /// <summary>Overwrite the first matching row by id without raising DataChanged.</summary>
        private static bool ReplaceMatchingRowRaw(
            string baseName,
            Func<Dictionary<string, string>, bool> match,
            Dictionary<string, string> values,
            bool unrestricted = false)
        {
            var rows = unrestricted
                ? SqliteInventory.ReadWithIdsUnrestricted(baseName)
                : SqliteInventory.ReadWithIds(baseName);
            foreach (var (id, map) in rows)
            {
                // This row is not the one to replace: keep scanning.
                if (!match(map))
                    continue;
                SqliteInventory.UpdateById(baseName, id, values);
                return true;
            }

            return false;
        }

        /// <summary>Map named values onto the table header order, including Lot # / Customer PO aliases.</summary>
        public static string[] NamedRow(string baseName, Dictionary<string, string> values)
        {
            return MapNamedRow(SqliteInventory.Headers(baseName), values);
        }

        /// <summary>Fill header cells from a dictionary, mapping PO # ↔ Customer PO / Lot # on older schemas.</summary>
        private static string[] MapNamedRow(string[] header, Dictionary<string, string> values)
        {
            bool hasLot = header.Any(h => h.Trim().Equals("Lot #", StringComparison.OrdinalIgnoreCase));
            var cells = new string[header.Length];
            for (int i = 0; i < header.Length; i++)
            {
                string name = header[i].Trim();
                // Dictionary has this header: use the matching value for this cell.
                if (TryNamed(values, name, out var value))
                    cells[i] = value;
                // Header is Customer PO but values used PO #: older sales schemas store customer PO as PO #.
                else if (name.Equals("Customer PO", StringComparison.OrdinalIgnoreCase) &&
                         TryNamed(values, "PO #", out value))
                    cells[i] = value;
                // No Lot # column, header is PO #, values used Lot #: map Lot # onto PO # after the Lot # column was dropped.
                else if (!hasLot &&
                         name.Equals("PO #", StringComparison.OrdinalIgnoreCase) &&
                         TryNamed(values, "Lot #", out value))
                    cells[i] = value;
                // No value for this header: leave the cell blank rather than null.
                else
                    cells[i] = "";
            }

            return cells;
        }

        /// <summary>Case-insensitive dictionary lookup used while mapping named rows onto headers.</summary>
        private static bool TryNamed(Dictionary<string, string> values, string key, out string value)
        {
            foreach (var pair in values)
            {
                // This dictionary key matches (case-insensitive): headers and tags differ in casing.
                if (pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    value = pair.Value ?? "";
                    return true;
                }
            }

            value = "";
            return false;
        }

        /// <summary>Insert positional fields as a named row, throwing when access denies the write.</summary>
        public static void AppendRow(string baseName, IEnumerable<string> fields)
        {
            // Insert outcome from positional fields; denied writes must throw so the UI shows the denial.
            var result = MutateInsert(baseName, RowFromFields(baseName, fields));
            // Insert was denied: throw so the UI shows the denial.
            if (!result.Ok)
                throw new InvalidOperationException(result.Message);
        }

        /// <summary>Zip positional cells onto the table header as a named dictionary.</summary>
        public static Dictionary<string, string> RowFromFields(string baseName, IEnumerable<string> fields)
        {
            var header = SqliteInventory.Headers(baseName);
            var cells = fields.ToList();
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < header.Length; i++)
                values[header[i]] = i < cells.Count ? cells[i] ?? "" : "";
            return values;
        }

        /// <summary>Build a named record from a grid row, skipping the add-column button.</summary>
        public static Dictionary<string, string> GridRowToRecord(DataGridView grid, int rowIndex)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DataGridViewColumn col in grid.Columns)
            {
                // "+" and Receive Payment are not data fields; including them would store a junk key.
                if (Theme.IsControlColumn(col))
                    continue;
                // File column name from Tag or Name, used as the dictionary key.
                string key = col.Tag as string ?? col.Name;
                // Column Tag/Name is blank: fall back to HeaderText so the cell still maps to a column.
                if (string.IsNullOrWhiteSpace(key))
                    key = col.HeaderText;
                map[key] = grid.Rows[rowIndex].Cells[col.Index].Value?.ToString() ?? "";
            }

            return map;
        }

        /// <summary>Overwrite the first matching row from positional fields and notify pages.</summary>
        public static bool ReplaceMatchingRow(
            string baseName,
            Func<Dictionary<string, string>, bool> match,
            IReadOnlyList<string> fields)
        {
            // No local folder and no live server session: cannot update without a store.
            if (!HasStore())
                return false;

            var header = SqliteInventory.Headers(baseName);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < header.Length; i++)
                values[header[i]] = i < fields.Count ? fields[i] ?? "" : "";

            foreach (var (id, map) in SqliteInventory.ReadWithIds(baseName))
            {
                // This row does not match: skip unrelated rows.
                if (!match(map))
                    continue;

                SqliteInventory.UpdateById(baseName, id, values);
                NotifyDataChanged();
                return true;
            }

            return false;
        }

        /// <summary>User-facing header: Order Date for Agreement Date, Lot # / PO # swap on older sales files.</summary>
        public static string DisplayColumnHeader(string baseName, string[] fileHeader, string name)
        {
            name = name.Trim();
            // Purchase-sales table: Agreement Date and Description have friendlier display names only on that table.
            if (baseName == PurchaseSales)
            {
                // Column is Agreement Date: show Order Date in the grid.
                if (name.Equals("Agreement Date", StringComparison.OrdinalIgnoreCase))
                    return "Order Date";
                // Column is Description: show Species for purchase lines.
                if (name.Equals("Description", StringComparison.OrdinalIgnoreCase))
                    return "Species";
                // Sale By Date is the product expiration typed on the PO line.
                if (name.Equals(SaleByDateColumn, StringComparison.OrdinalIgnoreCase))
                    return "Expiration Date";
            }

            // Item catalog: Fresh / Frozen is Product Condition (Fresh, Frozen, PF).
            if (baseName == ItemCodes &&
                name.Equals(ItemConditionColumn, StringComparison.OrdinalIgnoreCase))
                return "Product Condition";

            // Customers and vendors: Name is the company, Company is the DBA.
            if (baseName == Customers || baseName == Vendors)
            {
                // Older files stored a single Amount; customers show it as Credit Limit.
                if (baseName == Customers &&
                    name.Equals("Amount", StringComparison.OrdinalIgnoreCase))
                    return "Credit Limit";
                // Vendor Amount is the same payable as Current Balance.
                if (baseName == Vendors &&
                    name.Equals("Amount", StringComparison.OrdinalIgnoreCase))
                    return "Current Balance";
                return DisplayPartyColumn(name);
            }

            // Not the sales table: Lot # / Customer PO aliases only apply to sales.
            if (baseName != Sales)
                return name;

            // PO # on a sale is the purchase lot; Invoice # is the customer PO.
            if (name.Equals("PO #", StringComparison.OrdinalIgnoreCase))
                return "Lot #";
            if (name.Equals("Invoice #", StringComparison.OrdinalIgnoreCase))
                return "Customer PO";
            return name;
        }

        /// <summary>Customer/vendor file header → on-screen label (Name is Company, Company is DBA).</summary>
        public static string DisplayPartyColumn(string name)
        {
            if (name.Equals("Name", StringComparison.OrdinalIgnoreCase))
                return "Company";
            if (name.Equals("Company", StringComparison.OrdinalIgnoreCase))
                return "DBA";
            return name;
        }

        /// <summary>Preferred column order for each table, then any remaining file columns.</summary>
        private static int[] ColumnDisplayOrder(string baseName, string[] fileHeader)
        {
            // Preferred display-column names for this table, or null to keep file-header order.
            string[]? first = baseName switch
            {
                PurchaseSales => new[]
                {
                    "PO #",
                    "Record Status",
                    "Status",
                    "Ship Date",
                    "Order Date"
                },
                Sales => new[]
                {
                    "SO #",
                    "Record Status",
                    "Status",
                    "Ship Date",
                    "Lot #"
                },
                Customers => new[]
                {
                    "Record Status",
                    "Name",
                    "Company",
                    "Phone",
                    "Credit Limit",
                    "Current Balance"
                },
                Vendors => new[]
                {
                    "Record Status",
                    "Name",
                    "Company",
                    "Phone",
                    "Current Balance"
                },
                Invoices => new[]
                {
                    "Invoice #",
                    "SO #",
                    "PO #",
                    "Record Status",
                    "Type",
                    "Customer",
                    "Vendor",
                    "Ship Date",
                    "Due Date",
                    "Status",
                    "Paid",
                    "Outstanding"
                },
                BankTransactions => new[]
                {
                    "Date",
                    "Record Status",
                    "Status",
                    "Category",
                    "Amount",
                    "Account",
                    "Description",
                    "Invoice #"
                },
                ItemCodes => new[]
                {
                    "Record Status",
                    "Code",
                    "Description",
                    "Species",
                    "Pack Size"
                },
                Debits => new[]
                {
                    "Record Status",
                    "Debit #",
                    "Vendor",
                    "PO #",
                    "Date Submitted"
                },
                Credits => new[]
                {
                    "Record Status",
                    "Credit #",
                    "Customer",
                    "Invoice #",
                    "Date Submitted"
                },
                _ => null
            };

            // This table has no preferred column order: keep file-header order as-is.
            if (first == null)
                return Enumerable.Range(0, fileHeader.Length).ToArray();

            var used = new bool[fileHeader.Length];
            var order = new List<int>(fileHeader.Length);
            foreach (var want in first)
            {
                for (int i = 0; i < fileHeader.Length; i++)
                {
                    // This file column is already placed: do not add it twice when two preferred names map to it.
                    if (used[i])
                        continue;
                    // This column's display name is not the preferred one we are looking for: keep scanning.
                    if (!DisplayColumnHeader(baseName, fileHeader, fileHeader[i])
                            .Equals(want, StringComparison.OrdinalIgnoreCase))
                        continue;
                    order.Add(i);
                    used[i] = true;
                    break;
                }
            }

            for (int i = 0; i < fileHeader.Length; i++)
            {
                // Column was not in the preferred list: append remaining columns after the preferred ones.
                if (!used[i])
                    order.Add(i);
            }

            return order.ToArray();
        }

        /// <summary>Restore default or summary columns, then hide columns this user is not allowed to see.</summary>
        public static void ResetGridColumns(DataGridView grid)
        {
            string? baseName = grid.Tag is ColumnSearch search ? search.FileBaseName : null;
            // No saved default layout (or apply failed): fall back to summary-column visibility and order.
            if (!GridLayout.ApplyDefault(grid))
            {
                var summary = new List<string>();
                foreach (DataGridViewColumn col in grid.Columns)
                {
                    // "+" and Receive Payment are not part of the summary set.
                    if (Theme.IsControlColumn(col))
                        continue;

                    bool show = IsSummaryColumn(baseName ?? "", col.HeaderText) ||
                                ShownByDefault(grid, col.Tag as string ?? col.Name, col.HeaderText);
                    string key = col.Tag as string ?? col.Name;
                    // Customer/vendor details omit that party's name until the user adds the column.
                    if (HiddenByDefault(grid, key, col.HeaderText))
                        show = false;
                    // Record Status stays on full table pages so waiting rows have a label.
                    // History cards hide it by default; the waiting tint still shows.
                    if (IsRecordStatusColumn(col) &&
                        !HiddenByDefault(grid, key, col.HeaderText) &&
                        (string.IsNullOrWhiteSpace(baseName) ||
                         !DataAccess.IsColumnHidden(baseName, RecordStatus)))
                        show = true;
                    if (show && key.Length > 0)
                        summary.Add(key);
                }

                GridLayout.ApplyNames(grid, summary);
                GridLayout.Save(grid);
            }

            // Grid is bound to a table: hide per-user hidden columns; skip if we do not know the table.
            if (!string.IsNullOrWhiteSpace(baseName))
            {
                foreach (DataGridViewColumn col in grid.Columns)
                {
                    // "+" and Receive Payment: do not hide them as "hidden data columns".
                    if (Theme.IsControlColumn(col))
                        continue;
                    // File column name from Tag or Name, used for the hidden-column check.
                    string key = col.Tag as string ?? col.Name;
                    // This user is not allowed to see this column: hide it even if summary/default layout showed it.
                    if (DataAccess.IsColumnHidden(baseName, key) ||
                        DataAccess.IsColumnHidden(baseName, col.HeaderText))
                        col.Visible = false;
                    // Vendor/customer Amount is the legacy name for Current Balance / Credit Limit.
                    if (IsLegacyPartyAmountColumn(baseName, key))
                        col.Visible = false;
                    // Item shelf life moved to the purchase-line expiration date.
                    if (IsRetiredItemShelfLifeColumn(baseName, key))
                        col.Visible = false;
                    // Warehouse list is JSON in Shipping Address; edit it on New Customer.
                    if (IsWarehouseListColumn(baseName, key))
                        col.Visible = false;
                    // Party bank-account names are JSON; edit them on New Customer / New Vendor.
                    if (IsPartyBankAccountsColumn(baseName, key))
                        col.Visible = false;
                    // Split leftover is stored as JSON; Invoice # and party code are the visible fields.
                    if (IsBankAllocationsColumn(baseName, key))
                        col.Visible = false;
                    // Other extras are the named list on New Purchase / Create Sales Order, not raw JSON.
                    if (IsOtherChargesColumn(key))
                        col.Visible = false;
                    // Match status is how we read leftover vs fully applied; keep it on Banking.
                    if (IsBankMatchStatusColumn(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, col.HeaderText))
                        col.Visible = true;
                    // Category is how uncategorized lines pin to the top; keep it on Banking.
                    if (IsBankCategoryColumn(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, col.HeaderText))
                        col.Visible = true;
                    // Outstanding is remaining due; keep it on Invoices even if an older layout hid it.
                    if (IsInvoiceOutstandingColumn(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, col.HeaderText))
                        col.Visible = true;
                }
            }

            Theme.FitAllColumns(grid);
            // Grid has a ColumnSearch attached: refresh the search UI after column visibility changed.
            if (grid.Tag is ColumnSearch layout)
                layout.NotifyColumnsChanged();
        }

        /// <summary>True when this embedded invoices grid hides the party name/code until the user adds it.</summary>
        private static bool HiddenByDefault(DataGridView grid, string fileName, string display) =>
            DefaultColumnListContains(grid, hidden: true, fileName, display);

        /// <summary>True when a history-card grid should show a column that is not in the table summary set.</summary>
        private static bool ShownByDefault(DataGridView grid, string fileName, string display) =>
            DefaultColumnListContains(grid, hidden: false, fileName, display);

        private static bool DefaultColumnListContains(
            DataGridView grid,
            bool hidden,
            string fileName,
            string display)
        {
            if (grid.Tag is not ColumnSearch search)
                return false;
            var names = hidden ? search.HideByDefault : search.ShowByDefault;
            if (names == null)
                return false;
            foreach (var name in names)
            {
                if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(display, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>True when this invoice belongs to the customer or vendor on a history card.</summary>
        internal static bool InvoiceMatchesParty(
            Dictionary<string, string> invoice,
            bool vendor,
            string code,
            string name,
            string company)
        {
            code = (code ?? "").Trim();
            name = (name ?? "").Trim();
            company = (company ?? "").Trim();
            // New customer/vendor has no identity yet: do not list every invoice in the store.
            if (code.Length == 0 && name.Length == 0 && company.Length == 0)
                return false;
            if (vendor)
            {
                return MatchesVendor(invoice, code, name) ||
                       (company.Length > 0 &&
                        !company.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                        MatchesVendor(invoice, code, company));
            }

            return MatchesCustomer(invoice, code, name) ||
                   (company.Length > 0 &&
                    !company.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                    MatchesCustomer(invoice, code, company));
        }

        /// <summary>True for the compact set of columns shown before the user customizes layout.</summary>
        private static bool IsSummaryColumn(string baseName, string displayHeader)
        {
            string[]? visible = baseName switch
            {
                PurchaseSales => new[] { "PO #", "Record Status", "Status", "Ship Date", "Order Date" },
                Sales => new[] { "SO #", "Record Status", "Status", "Ship Date", "Lot #" },
                Customers => new[] { "Record Status", "Company", "DBA", "Phone", "Credit Limit", "Current Balance" },
                Vendors => new[] { "Record Status", "Company", "DBA", "Phone", "Current Balance" },
                Invoices => new[] { "Invoice #", "SO #", "PO #", "Record Status", "Type", "Customer", "Vendor", "Ship Date", "Due Date", "Status", "Paid", "Outstanding" },
                BankTransactions => new[] { "Date", "Record Status", "Status", "Category", "Amount", "Account", "Description", "Invoice #" },
                _ => null
            };
            // This table has no compact summary set: show every column until the user customizes.
            if (visible == null)
                return true;

            return visible.Any(name =>
                name.Equals(displayHeader, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>True for the leftover Amount column on customers (Credit Limit) or vendors (Current Balance).</summary>
        private static bool IsLegacyPartyAmountColumn(string? baseName, string fileName)
        {
            if (!fileName.Equals("Amount", StringComparison.OrdinalIgnoreCase))
                return false;
            return baseName == Vendors || baseName == Customers;
        }

        /// <summary>True for the leftover item-catalog shelf-life column; expiration is on the purchase line.</summary>
        internal static bool IsRetiredItemShelfLifeColumn(string? baseName, string fileName)
        {
            return baseName == ItemCodes &&
                   fileName.Equals(ShelfLifeMonthsColumn, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True for the customer warehouse JSON stored in Shipping Address.</summary>
        internal static bool IsWarehouseListColumn(string? baseName, string fileName)
        {
            return baseName == Customers &&
                   fileName.Equals(ShippingAddressColumn, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True for the customer/vendor bank-account name JSON.</summary>
        internal static bool IsPartyBankAccountsColumn(string? baseName, string fileName)
        {
            return (baseName == Customers || baseName == Vendors) &&
                   fileName.Equals(BankAccountsColumn, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True for the bank-line allocations JSON; leftover is applied through Receive Payment.</summary>
        internal static bool IsBankAllocationsColumn(string? baseName, string fileName)
        {
            return baseName == BankTransactions &&
                   fileName.Equals(BankFeed.AllocationsColumn, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True for the named Other extras JSON on purchases and sales.</summary>
        internal static bool IsOtherChargesColumn(string fileName) =>
            fileName.Equals(OtherChargesColumn, StringComparison.OrdinalIgnoreCase);

        /// <summary>True for the computed match status on bank lines.</summary>
        internal static bool IsBankMatchStatusColumn(string? baseName, string fileName)
        {
            return baseName == BankTransactions &&
                   fileName.Equals(BankFeed.MatchStatusColumn, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True for the Admin-managed Category on bank lines.</summary>
        internal static bool IsBankCategoryColumn(string? baseName, string fileName)
        {
            return baseName == BankTransactions &&
                   fileName.Equals(BankFeed.CategoryColumn, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True for remaining-due Outstanding on invoices.</summary>
        internal static bool IsInvoiceOutstandingColumn(string? baseName, string fileName)
        {
            return baseName == Invoices &&
                   fileName.Equals("Outstanding", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when the column is Record Status.</summary>
        private static bool IsRecordStatusColumn(DataGridViewColumn col)
        {
            string key = col.Tag as string ?? col.Name;
            return key.Equals(RecordStatus, StringComparison.OrdinalIgnoreCase) ||
                   col.HeaderText.Equals(RecordStatus, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Yellow fill on Live Not categorized Banking rows. Waiting review tints stay as they are.</summary>
        private static void StyleUncategorizedBankRow(DataGridViewRow row)
        {
            var grid = row.DataGridView;
            if (grid == null)
                return;
            // Waiting add/edit/delete already painted their own fill.
            if (row.DefaultCellStyle.BackColor != Color.Empty)
                return;

            string category = "";
            foreach (DataGridViewColumn col in grid.Columns)
            {
                string key = col.Tag as string ?? col.Name;
                if (!key.Equals(BankFeed.CategoryColumn, StringComparison.OrdinalIgnoreCase) &&
                    !col.HeaderText.Equals(BankFeed.CategoryColumn, StringComparison.OrdinalIgnoreCase))
                    continue;
                category = row.Cells[col.Index].Value?.ToString() ?? "";
                break;
            }

            if (!BankCategories.IsUncategorized(category))
                return;

            row.DefaultCellStyle.BackColor = Theme.UncategorizedFill;
            row.DefaultCellStyle.SelectionBackColor = Theme.GoldLight;
            row.DefaultCellStyle.ForeColor = Theme.Navy;
        }

        /// <summary>Color waiting-add/edit/delete rows and bold the Record Status cell.</summary>
        private static void StyleRecordStatusRow(DataGridViewRow row, string status)
        {
            // Queued add: gold/navy so waiting-add rows are obvious.
            if (status.Equals(RecordWaitingAdd, StringComparison.OrdinalIgnoreCase))
            {
                row.DefaultCellStyle.BackColor = Theme.WaitAddFill;
                row.DefaultCellStyle.SelectionBackColor = Theme.GoldLight;
                row.DefaultCellStyle.ForeColor = Theme.Navy;
            }
            // Queued edit: different fill so edit vs add vs delete are distinct.
            else if (status.Equals(RecordWaitingEdit, StringComparison.OrdinalIgnoreCase))
            {
                row.DefaultCellStyle.BackColor = Theme.WaitEditFill;
                row.DefaultCellStyle.SelectionBackColor = Theme.GoldLight;
                row.DefaultCellStyle.ForeColor = Theme.Navy;
            }
            // Queued delete: danger colors so delete-pending rows stand out.
            else if (status.Equals(RecordWaitingDelete, StringComparison.OrdinalIgnoreCase))
            {
                row.DefaultCellStyle.BackColor = Theme.DangerFill;
                row.DefaultCellStyle.SelectionBackColor = Color.FromArgb(240, 180, 170);
                row.DefaultCellStyle.ForeColor = Theme.Danger;
            }

            // Row is Live (or other non-waiting): do not bold Record Status on normal rows.
            if (!IsWaitingStatus(status))
                return;

            foreach (DataGridViewCell cell in row.Cells)
            {
                // Owning DataGridView for this row; null when the row is detached.
                var grid = row.DataGridView;
                // Row is not attached to a grid: Columns lookup would throw.
                if (grid == null)
                    break;
                var col = grid.Columns[cell.ColumnIndex];
                // This cell is not Record Status: only bold that cell, not the whole row's fonts.
                if (!IsRecordStatusColumn(col))
                    continue;
                cell.Style.Font = Theme.BodyBold;
                break;
            }
        }

        /// <summary>Display account numbers as last-four only in grids.</summary>
        private static void MaskAccountCells(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            // Not a grid event, or header/new-row index: formatting would throw or mask the wrong cell.
            if (sender is not DataGridView grid || e.RowIndex < 0 || e.ColumnIndex < 0)
                return;
            var col = grid.Columns[e.ColumnIndex];
            // File column name from Tag or Name, used to detect the Account Number column.
            string key = col.Tag as string ?? col.Name;
            // This column is not Account Number: do not mask other numeric columns.
            if (!key.Equals(AccountNumber, StringComparison.OrdinalIgnoreCase) &&
                !col.HeaderText.Equals(AccountNumber, StringComparison.OrdinalIgnoreCase))
                return;
            e.Value = MaskAccountNumber(e.Value?.ToString());
            e.FormattingApplied = true;
        }

        /// <summary>True for any of the three queued Record Status values.</summary>
        private static bool IsWaitingStatus(string status) =>
            status.Equals(RecordWaitingAdd, StringComparison.OrdinalIgnoreCase) ||
            status.Equals(RecordWaitingEdit, StringComparison.OrdinalIgnoreCase) ||
            status.Equals(RecordWaitingDelete, StringComparison.OrdinalIgnoreCase);

        /// <summary>Raised after inserts, updates, deletes, and imports so open pages reload.</summary>
        public static event Action? DataChanged;

        /// <summary>Tell open pages the inventory tables changed.</summary>
        public static void NotifyDataChanged() => DataChanged?.Invoke();

        /// <summary>Flip the Current/Old toggle and reload open pages.</summary>
        public static void SetViewingOldInventory(bool oldInventory)
        {
            // Toggle is already in the requested state: skip reload so flipping Current/Old to the same value does not refresh every page.
            if (AppState.ViewingOldInventory == oldInventory)
                return;

            AppState.ViewingOldInventory = oldInventory;
            NotifyDataChanged();
            Navigator.RefreshOpenPages();
        }

        /// <summary>Row count for a table in the current view, or 0 when no folder is selected.</summary>
        public static int CountDataRows(string baseName)
        {
            // No local folder and no live server session: Count would fail; 0 is the empty-state count.
            if (!HasStore())
                return 0;

            return SqliteInventory.Count(baseName);
        }

        /// <summary>Rebuild grid columns and rows off the UI thread, with a faded spinner until apply finishes.</summary>
        public static void FillGrid(DataGridView grid, string baseName) =>
            FillGrid(grid, baseName, include: null);

        /// <summary>
        /// Rebuild the grid. <paramref name="include"/> keeps a subset of rows (customer/vendor history).
        /// Null include keeps every visible record.
        /// </summary>
        public static void FillGrid(
            DataGridView grid,
            string baseName,
            Func<Dictionary<string, string>, bool>? include)
        {
            // DataPageHasIdleSearch is true when TableSearchStage._active is false (centered overlay).
            // Skip the worker + spinner until the user types or sets dates; SetActive(true) then
            // calls HighlightCurrentPage which re-enters FillGrid with the overlay gone.
            if (grid.FindForm() is Form page && UiStyle.DataPageHasIdleSearch(page))
                return;

            GridLoadHost.Run(
                grid,
                token => PrepareGridFill(baseName, token, include),
                data => ApplyGridFill(grid, baseName, data));
        }

        /// <summary>Read headers and row cells without touching the grid. Safe on a worker thread.</summary>
        private static GridFillData PrepareGridFill(
            string baseName,
            CancellationToken token,
            Func<Dictionary<string, string>, bool>? include)
        {
            // Reading customers: older DBs lack Address/Email/etc.; add those columns before the grid read.
            if (baseName == Customers)
                EnsureCustomerColumns();
            // Reading vendors: same schema backfill for vendor extra columns.
            if (baseName == Vendors)
                EnsureFileColumns(Vendors, "Company", "Phone", "Current Balance", "Notes", "Description", RoutingNumber, AccountNumber, BankAccountsColumn);
            if (baseName == ItemCodes)
                EnsureItemColumns();
            if (baseName == PurchaseSales)
                EnsurePurchaseColumns();
            if (baseName == Sales)
                EnsureSalesColumns();
            if (baseName == BankTransactions)
                BankFeed.EnsureSchema();

            var data = new GridFillData();
            // No local folder, no live server session, or table/db missing: ApplyGridFill shows the empty-store hint.
            if (!HasStore() || !Exists(baseName))
            {
                data.NoFolder = true;
                return data;
            }

            data.Header = SqliteInventory.Headers(baseName);
            data.Order = ColumnDisplayOrder(baseName, data.Header);
            var records = VisibleRecords(baseName);
            Dictionary<string, decimal>? vendorOwed = null;
            Dictionary<string, decimal>? customerOwed = null;
            // Vendor grid: Current Balance is lots plus bank payments, not the stored Amount cell.
            if (baseName == Vendors)
                vendorOwed = VendorCurrentBalances(records);
            // Customer grid: Current Balance is open issued invoices, scanned on this worker.
            else if (baseName == Customers)
                customerOwed = CustomerCurrentBalances(records);
            data.Rows = new List<(object[] Cells, string Status)>(records.Count);
            // record is one visible table row turned into grid cells plus Record Status.
            foreach (var record in records)
            {
                token.ThrowIfCancellationRequested();
                // Customer/vendor history passes include so other parties' invoices stay off this grid.
                if (include != null && !include(record))
                    continue;
                var cells = new object[data.Order.Length];
                string? owedText = null;
                var owedMap = vendorOwed ?? customerOwed;
                if (owedMap != null)
                {
                    string code = GetRecord(record, "Code").Trim();
                    if (code.Length > 0 && owedMap.TryGetValue(code, out decimal owed))
                        owedText = MoneyFormat.Plain(owed);
                }

                for (int n = 0; n < data.Order.Length; n++)
                {
                    int c = data.Order[n];
                    string header = data.Header[c];
                    string value = GetRecord(record, header);
                    // Overlay computed receivable/payable onto Current Balance.
                    if (owedText != null &&
                        header.Equals("Current Balance", StringComparison.OrdinalIgnoreCase))
                        value = owedText;
                    // Vendor Amount is the same payable; customer Amount is Credit Limit and stays.
                    if (owedText != null &&
                        vendorOwed != null &&
                        header.Equals("Amount", StringComparison.OrdinalIgnoreCase))
                        value = owedText;
                    // Older customer files stored the credit amount in Amount.
                    if (baseName == Customers &&
                        header.Equals("Credit Limit", StringComparison.OrdinalIgnoreCase) &&
                        value.Trim().Length == 0)
                        value = GetRecord(record, "Amount");
                    // Item catalog: show PF for previously-frozen rows.
                    if (baseName == ItemCodes &&
                        header.Equals(ItemConditionColumn, StringComparison.OrdinalIgnoreCase) &&
                        value.Trim().Length > 0)
                        value = NormalizeItemCondition(value);
                    // This cell is Record Status: blank older rows should display Live, not empty.
                    if (header.Trim().Equals(RecordStatus, StringComparison.OrdinalIgnoreCase))
                        value = string.IsNullOrWhiteSpace(value) ? RecordLive : value.Trim();
                    // Match status is computed from allocations so leftover and legacy Invoice # stay honest.
                    if (baseName == BankTransactions &&
                        header.Trim().Equals(BankFeed.MatchStatusColumn, StringComparison.OrdinalIgnoreCase))
                        value = BankFeed.MatchStatus(record);
                    // Blank Category on older lines displays as Not categorized so they pin to the top.
                    if (baseName == BankTransactions &&
                        header.Trim().Equals(BankFeed.CategoryColumn, StringComparison.OrdinalIgnoreCase))
                        value = BankCategories.Display(value);
                    // Outstanding is remaining due: paid/closed rows show 0 even if the stored cell is stale.
                    if (baseName == Invoices &&
                        header.Equals("Outstanding", StringComparison.OrdinalIgnoreCase))
                    {
                        decimal due = InvoiceIsClosed(record) ? 0m : InvoiceOutstanding(record);
                        value = MoneyFormat.Plain(due);
                    }
                    cells[n] = value;
                }

                data.Rows.Add((cells, StatusOf(record)));
            }

            if (baseName == BankTransactions)
                PinUncategorizedBankRows(data);

            return data;
        }

        /// <summary>Not categorized first, keeping the existing order inside each group.</summary>
        private static void PinUncategorizedBankRows(GridFillData data)
        {
            int cat = -1;
            for (int n = 0; n < data.Order.Length; n++)
            {
                int c = data.Order[n];
                if (c < 0 || c >= data.Header.Length)
                    continue;
                if (!data.Header[c].Trim().Equals(BankFeed.CategoryColumn, StringComparison.OrdinalIgnoreCase))
                    continue;
                cat = n;
                break;
            }

            if (cat < 0)
                return;

            var top = new List<(object[] Cells, string Status)>();
            var rest = new List<(object[] Cells, string Status)>();
            foreach (var row in data.Rows)
            {
                string category = cat < row.Cells.Length ? row.Cells[cat]?.ToString() ?? "" : "";
                if (BankCategories.IsUncategorized(category))
                    top.Add(row);
                else
                    rest.Add(row);
            }

            data.Rows.Clear();
            data.Rows.AddRange(top);
            data.Rows.AddRange(rest);
        }

        /// <summary>Apply prepared columns and rows on the UI thread.</summary>
        private static void ApplyGridFill(DataGridView grid, string baseName, GridFillData data)
        {
            GridLayout.BeginUpdate();
            grid.Columns.Clear();
            grid.Rows.Clear();
            try
            {
                // Prepare found no folder/table: show the Settings hint instead of an empty grid that looks like no data.
                if (data.NoFolder)
                {
                    grid.Columns.Add("Status", "Status");
                    grid.Rows.Add(DataLink.UseInventoryServer
                        ? "Not connected to the inventory server"
                        : "Select a data folder in Settings");
                    return;
                }

                foreach (int c in data.Order)
                {
                    string fileName = data.Header[c].Trim();
                    string display = DisplayColumnHeader(baseName, data.Header, fileName);
                    int index = grid.Columns.Add(fileName, display);
                    grid.Columns[index].Tag = fileName;
                    // Party invoice grids hide Customer or Vendor until the user adds that column.
                    grid.Columns[index].Visible =
                        (IsSummaryColumn(baseName, display) ||
                         ShownByDefault(grid, fileName, display)) &&
                        !HiddenByDefault(grid, fileName, display);
                }

                Theme.EnsureAddColumn(grid);
                if (baseName == Invoices)
                    Theme.EnsureActionColumn(grid);
                grid.CellFormatting -= MaskAccountCells;
                grid.CellFormatting += MaskAccountCells;
                string layout = baseName;
                if (grid.Tag is ColumnSearch layoutSearch &&
                    !string.IsNullOrWhiteSpace(layoutSearch.LayoutKey))
                    layout = layoutSearch.LayoutKey;
                GridLayout.Apply(grid, layout);
                foreach (DataGridViewColumn col in grid.Columns)
                {
                    // "+" and Receive Payment stay visible even when other columns are hidden.
                    if (Theme.IsControlColumn(col))
                        continue;
                    // File column name from Tag or Name, used for the hidden-column check.
                    string key = col.Tag as string ?? col.Name;
                    // This user is not allowed to see this column: hide it even if the summary layout showed it.
                    if (DataAccess.IsColumnHidden(baseName, key) ||
                        DataAccess.IsColumnHidden(baseName, col.HeaderText))
                    {
                        col.Visible = false;
                        continue;
                    }

                    // Vendor/customer Amount is the legacy name for Current Balance / Credit Limit.
                    if (IsLegacyPartyAmountColumn(baseName, key))
                        col.Visible = false;
                    // Item shelf life moved to the purchase-line expiration date.
                    if (IsRetiredItemShelfLifeColumn(baseName, key))
                        col.Visible = false;
                    // Warehouse list is JSON in Shipping Address; edit it on New Customer.
                    if (IsWarehouseListColumn(baseName, key))
                        col.Visible = false;
                    // Party bank-account names are JSON; edit them on New Customer / New Vendor.
                    if (IsPartyBankAccountsColumn(baseName, key))
                        col.Visible = false;
                    // Split leftover is stored as JSON; Invoice # and party code are the visible fields.
                    if (IsBankAllocationsColumn(baseName, key))
                        col.Visible = false;
                    // Other extras are the named list on New Purchase / Create Sales Order, not raw JSON.
                    if (IsOtherChargesColumn(key))
                        col.Visible = false;
                    // Match status is how we read leftover vs fully applied; keep it on Banking.
                    if (IsBankMatchStatusColumn(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, col.HeaderText))
                        col.Visible = true;
                    // Category is how uncategorized lines pin to the top; keep it on Banking.
                    if (IsBankCategoryColumn(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, col.HeaderText))
                        col.Visible = true;
                    // Outstanding is remaining due; keep it on Invoices even if an older layout hid it.
                    if (IsInvoiceOutstandingColumn(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, key) &&
                        !DataAccess.IsColumnHidden(baseName, col.HeaderText))
                        col.Visible = true;
                }

                // row is one prepared grid line: cell values in display order plus Record Status for coloring.
                foreach (var row in data.Rows)
                {
                    int rowIndex = grid.Rows.Add(row.Cells);
                    StyleRecordStatusRow(grid.Rows[rowIndex], row.Status);
                    if (baseName == BankTransactions)
                        StyleUncategorizedBankRow(grid.Rows[rowIndex]);
                }

                MarkReceivePaymentCells(grid, baseName);
            }
            finally
            {
                GridLayout.EndUpdate();
                // Grid has a ColumnSearch attached: rebuild the search UI against the new columns; skip if none.
                if (grid.Tag is ColumnSearch search)
                {
                    search.FileBaseName = baseName;
                    search.Rebuild();
                }
            }
        }

        /// <summary>Put a Receive Payment chip on each invoice row; dull it when remaining is zero.</summary>
        private static void MarkReceivePaymentCells(DataGridView grid, string baseName)
        {
            if (baseName != Invoices)
                return;
            int action = Theme.ActionColumnIndex(grid);
            if (action < 0)
                return;

            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.IsNewRow)
                    continue;
                var record = GridRowToRecord(grid, row.Index);
                var cell = row.Cells[action];
                cell.Value = "Receive Payment";
                cell.Tag = CanReceiveInvoicePayment(record);
            }
        }

        private sealed class GridFillData
        {
            public bool NoFolder;
            public string[] Header = Array.Empty<string>();
            public int[] Order = Array.Empty<int>();
            public List<(object[] Cells, string Status)> Rows = new();
        }

        /// <summary>Import a CSV into the current page's table when headings match and the user has auto-write.</summary>
        public static bool TryImportCsv(string sourcePath, out string message)
        {
            string baseName = GetPageFileBaseName(Navigator.CurrentPage);

            // Current page is not a table page: import has nowhere to put rows.
            if (string.IsNullOrWhiteSpace(baseName))
            {
                message = "This page does not have a table in the database.";
                return false;
            }

            // User does not have auto-write: import would bypass Confirm review.
            if (DataAccess.WriteMode(baseName) != DataWriteMode.Auto)
            {
                message = "Import requires automatic add / edit / delete access.";
                return false;
            }

            // No local folder and no live server session: InsertMany needs the store.
            if (!HasStore())
            {
                message = AppLock.NeedStoreMessage();
                return false;
            }

            // Chosen CSV is gone: ReadAllLines would throw.
            if (!File.Exists(sourcePath))
            {
                message = "The selected file could not be found.";
                return false;
            }

            var sourceRows = CsvIO.Read(sourcePath);
            // CsvIO parsed zero rows: empty after CSV parse (quotes/blank).
            if (sourceRows.Count == 0)
            {
                message = "The selected file is empty.";
                return false;
            }

            string[] expectedHeader = GetExpectedHeader(baseName).Split(',');
            var incomingHeader = sourceRows[0]
                .Select(h => h.Trim().Trim('\uFEFF'))
                .ToArray();
            bool exact = NormalizeHeader(string.Join(",", incomingHeader)) ==
                         NormalizeHeader(GetExpectedHeader(baseName));
            // Header is not exact, and it is not a compatible customer/vendor subset: importing mismatched columns would write values under the wrong headers.
            if (!exact &&
                ((baseName != Customers && baseName != Vendors) ||
                 !IncomingMapsToExpected(incomingHeader, expectedHeader)))
            {
                message =
                    "The file headings do not match this page.\n\n" +
                    "Expected:\n" + GetExpectedHeader(baseName) + "\n\n" +
                    "Found:\n" + CsvIO.Join(incomingHeader);
                return false;
            }

            // Importing customers: older DBs lack extra party columns; add them before InsertMany.
            if (baseName == Customers)
                EnsureCustomerColumns();
            // Importing vendors: same schema backfill for vendor extra columns.
            if (baseName == Vendors)
                EnsureFileColumns(Vendors, "Company", "Phone", "Current Balance", "Notes", "Description", RoutingNumber, AccountNumber, BankAccountsColumn);
            // Importing items: pack size, shelf life, and minimum profit columns on older DBs.
            if (baseName == ItemCodes)
                EnsureItemColumns();

            SqliteInventory.EnsureCreated();

            // Header only, no data rows: do not claim a successful import when nothing was loaded.
            if (sourceRows.Count < 2)
            {
                message = "Headings matched, but there were no data rows to import.";
                return false;
            }

            bool keyed = baseName == Customers || baseName == Vendors || baseName == ItemCodes;
            var existingCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (keyed)
            {
                foreach (var record in ReadAllRecords(baseName))
                {
                    string code = GetRecord(record, "Code").Trim();
                    if (code.Length > 0)
                        existingCodes.Add(code);
                }
            }

            var batch = new List<Dictionary<string, string>>();
            int skipped = 0;
            for (int i = 1; i < sourceRows.Count; i++)
            {
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int c = 0; c < incomingHeader.Length; c++)
                    values[incomingHeader[c].Trim().Trim('\uFEFF')] = c < sourceRows[i].Length ? sourceRows[i][c] : "";
                if (keyed)
                {
                    string code = GetRecord(values, "Code").Trim();
                    if (code.Length == 0 || existingCodes.Contains(code))
                    {
                        skipped++;
                        continue;
                    }

                    existingCodes.Add(code);
                    values[RecordStatus] = GetRecord(values, RecordStatus).Trim().Length > 0
                        ? GetRecord(values, RecordStatus).Trim()
                        : RecordLive;
                    if (baseName == Customers)
                        values["Credit Limit"] = MoneyFormat.Store(GetRecord(values, "Credit Limit"));
                    if (baseName == Vendors)
                    {
                        values["Amount"] = MoneyFormat.Store(GetRecord(values, "Amount"));
                        values["Current Balance"] = MoneyFormat.Store(GetRecord(values, "Current Balance"));
                    }
                }

                batch.Add(values);
            }

            if (batch.Count == 0)
            {
                message = skipped > 0
                    ? $"No new rows imported. {skipped} already had that code."
                    : "Headings matched, but there were no data rows to import.";
                return skipped > 0;
            }

            int imported = SqliteInventory.InsertMany(baseName, batch);
            message = skipped > 0
                ? $"{imported} row(s) imported into {baseName}. {skipped} skipped because that code already exists."
                : $"{imported} row(s) imported into {baseName}.";
            NotifyDataChanged();
            return true;
        }

        /// <summary>True when every incoming heading exists on the expected customer/vendor header.</summary>
        private static bool IncomingMapsToExpected(string[] incoming, string[] expected)
        {
            // No incoming headings: an empty header is not a valid mapping.
            if (incoming.Length == 0)
                return false;

            foreach (var column in incoming)
            {
                string name = column.Trim();
                // Blank heading: skip empty names so they do not fail the mapping.
                if (name.Length == 0)
                    continue;
                // This incoming heading is not on the expected schema: unknown columns would be imported under names the table does not use.
                if (!expected.Any(e => e.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
                    return false;
            }

            return true;
        }

        /// <summary>Parse the term date from a live CSV name table_yyyy-MM-dd.csv; archived names with two dates fail.</summary>
        internal static bool TryParseStartDate(string fileName, string baseName, out DateTime date)
        {
            date = default;
            string noExt = Path.GetFileNameWithoutExtension(fileName);
            string prefix = baseName + "_";

            // Filename is not table_...: other CSVs in the folder are not this table's leftovers.
            if (!noExt.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return false;

            string rest = noExt.Substring(prefix.Length);

            // live file: deals_2026-08-27
            // ignore already-archived style names that accidentally sit in root
            if (rest.Contains('_'))
                return false;

            return DateTime.TryParse(rest, out date);
        }

        /// <summary>Lowercase, trimmed heading list used to compare import files to the expected schema.</summary>
        private static string NormalizeHeader(string header)
        {
            var parts = header
                .Split(',')
                .Select(part => part.Trim().Trim('"').ToLowerInvariant());

            return string.Join(",", parts);
        }
    }

    /// <summary>Home-screen totals for the four Command Center cards.</summary>
    public readonly record struct DashboardSummary(
        decimal Revenue,
        decimal Outstanding,
        decimal LateFees,
        int Deals,
        int OverdueInvoices,
        bool ViewingOld);
}