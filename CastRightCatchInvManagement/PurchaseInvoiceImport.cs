using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace CastRightCatchInvManagement
{
    /// <summary>
    /// Reads another company's invoice PDF into a purchase draft. Layouts vary, so the form
    /// is filled for review rather than saved blindly.
    /// </summary>
    internal static class PurchaseInvoiceImport
    {
        /// <summary>Ask the user for an invoice PDF and return its name and bytes.</summary>
        public static bool TryPick(IWin32Window? owner, out string fileName, out byte[] bytes)
        {
            fileName = "";
            bytes = Array.Empty<byte>();
            using var dialog = new OpenFileDialog
            {
                Title = "Choose an invoice PDF",
                Filter = "PDF files (*.pdf)|*.pdf|All files (*.*)|*.*",
                CheckFileExists = true
            };
            string testData = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "test data"));
            if (Directory.Exists(testData))
                dialog.InitialDirectory = testData;
            // Cancel should not treat the last path as a pick.
            if (dialog.ShowDialog(owner) != DialogResult.OK)
                return false;

            fileName = Path.GetFileName(dialog.FileName);
            bytes = File.ReadAllBytes(dialog.FileName);
            return bytes.Length > 0;
        }

        /// <summary>Pick and parse an invoice PDF, or null when the user cancels or the file cannot be read.</summary>
        public static PurchaseInvoiceDraft? TryLoadPicked(IWin32Window? owner)
        {
            if (!TryPick(owner, out string fileName, out byte[] bytes))
                return null;

            try
            {
                return Read(bytes, fileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    "Import Invoice PDF",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return null;
            }
        }

        /// <summary>
        /// Incoming vendor invoices go to New Purchase; invoices we issued go to Create Invoice.
        /// Returns false when the user cancels or access is denied.
        /// </summary>
        public static bool RoutePicked(IWin32Window? owner)
        {
            var draft = TryLoadPicked(owner);
            if (draft == null)
                return false;

            bool? incoming = AskIncoming(owner, draft);
            if (incoming == null)
                return false;
            if (!ConfirmBlank(owner, draft, incoming.Value))
                return false;

            if (incoming.Value)
                AddPurchase.QueueImport(draft);
            else
                InvoicePdf.QueueImport(draft);
            return true;
        }

        /// <summary>Parser decision, or Yes/No when the PDF did not say incoming vs issued. Null is cancel.</summary>
        public static bool? AskIncoming(IWin32Window? owner, PurchaseInvoiceDraft draft)
        {
            if (draft.Incoming is bool known)
                return known;

            var ask = MessageBox.Show(
                owner,
                "Could not tell if this is a vendor invoice we received, or an invoice we issued.\n\nYes = incoming (purchase order).\nNo = outgoing (invoice we issued).",
                "Import Invoice PDF",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);
            if (ask == DialogResult.Cancel)
                return null;
            return ask == DialogResult.Yes;
        }

        /// <summary>Ask before attaching an unreadable or scan-only PDF as a blank draft.</summary>
        public static bool ConfirmBlank(IWin32Window? owner, PurchaseInvoiceDraft draft, bool incoming)
        {
            string dest = incoming ? "New Purchase" : "Create Invoice";
            if (draft.Error is { Length: > 0 })
            {
                return MessageBox.Show(
                    owner,
                    "Could not read that PDF (" + draft.Error + ").\n\nAttach it and fill " + dest + " by hand?",
                    "Import Invoice PDF",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) == DialogResult.Yes;
            }

            if (draft.HasText)
                return true;

            return MessageBox.Show(
                owner,
                "This PDF has no readable text (it may be a scan).\n\nAttach it and fill " + dest + " by hand?",
                "Import Invoice PDF",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        /// <summary>Store the vendor invoice PDF on the purchase PO so it can be reopened later.</summary>
        public static void AttachToPo(string po, string fileName, byte[] bytes)
        {
            po = (po ?? "").Trim();
            // Source PDFs are keyed by PO #.
            if (po.Length == 0)
                throw new InvalidOperationException("This purchase has no PO number.");
            // An empty file would overwrite a stored invoice with nothing.
            if (bytes == null || bytes.Length == 0)
                throw new InvalidOperationException("That PDF is empty.");

            DataFiles.SaveStoredPdf(
                DataFiles.PdfKindPurchaseInvoice,
                po,
                string.IsNullOrWhiteSpace(fileName) ? "vendor-invoice.pdf" : fileName,
                bytes);
        }

        /// <summary>Parse a vendor/customer invoice PDF into a draft for New Purchase or Create Invoice to review.</summary>
        public static PurchaseInvoiceDraft Read(byte[] pdf, string fileName)
        {
            var draft = new PurchaseInvoiceDraft
            {
                FileName = string.IsNullOrWhiteSpace(fileName) ? "vendor-invoice.pdf" : fileName,
                Pdf = pdf ?? Array.Empty<byte>()
            };
            // Keep the empty file so Create Invoice can still attach it by hand.
            if (draft.Pdf.Length == 0)
                return draft;

            List<PdfLine> lines;
            try
            {
                lines = ExtractLines(draft.Pdf);
            }
            // Scans and broken PDFs should still be attached; fill the form by hand.
            catch (Exception ex)
            {
                draft.Error = ex.Message;
                return draft;
            }

            draft.HasText = lines.Any(line => line.Text.Length > 0);
            // No extractable text: still return the PDF bytes for a manual fill.
            if (!draft.HasText)
                return draft;

            string blob = string.Join("\n", lines.Select(line => line.Text));
            string header = string.Join("\n", lines.Take(14).Select(line => line.Text));
            string soldTo = SectionAfter(lines, @"Sold\s*To", @"Bill\s*To", @"Invoice\s*To");
            string shipTo = SectionAfter(lines, @"Ship\s*To", @"Deliver\s*To", @"Ship\s*To\s*Address");
            MatchVendor(draft, header);
            MatchVendorFromFile(draft);
            MatchCustomer(draft, soldTo.Length > 0 ? soldTo : blob);
            MatchLabels(draft, blob, lines, draft.FileName);
            MatchLines(draft, lines);
            FillVendorFromLetterhead(draft, lines);
            draft.SoldTo = CleanBlock(soldTo);
            draft.ShipTo = CleanBlock(shipTo);
            DetectDirection(draft, header, soldTo, blob);
            CaptureInvoiceTotal(draft, lines);
            ExpandPackageSplits(draft);
            AppendLotToDescription(draft);
            CheckLineTotals(draft);
            return draft;
        }

        /// <summary>Group PDF words into visual lines, falling back to page text when words are missing.</summary>
        private static List<PdfLine> ExtractLines(byte[] pdf)
        {
            var result = new List<PdfLine>();
            using var doc = PdfDocument.Open(pdf);
            int pageNo = 0;
            foreach (var page in doc.GetPages())
            {
                pageNo++;
                var words = page.GetWords()
                    .Select(word => new PdfWord(
                        Clean(word.Text),
                        word.BoundingBox.Left,
                        word.BoundingBox.Bottom,
                        word.BoundingBox.Width))
                    .Where(word => word.Text.Length > 0)
                    .OrderByDescending(word => word.Y)
                    .ThenBy(word => word.X)
                    .ToList();
                // Some invoices have no word boxes; page.Text is the only extractable content.
                if (words.Count == 0)
                {
                    string pageText = Clean(page.Text);
                    // Empty page.Text is a scan with nothing to parse.
                    if (pageText.Length > 0)
                    {
                        foreach (string raw in pageText.Split('\n'))
                        {
                            string text = Clean(raw);
                            // Skip blank splits so they do not become empty product rows.
                            if (text.Length > 0)
                                result.Add(new PdfLine(pageNo, 0, text, Array.Empty<PdfWord>()));
                        }
                    }

                    continue;
                }

                var bucket = new List<PdfWord>();
                double baseline = words[0].Y;
                foreach (var word in words)
                {
                    // A jump in Y starts a new visual line.
                    if (bucket.Count > 0 && Math.Abs(word.Y - baseline) > 3.2)
                    {
                        result.Add(ToLine(pageNo, bucket));
                        bucket.Clear();
                        baseline = word.Y;
                    }

                    // First word on a line sets the baseline for the rest.
                    if (bucket.Count == 0)
                        baseline = word.Y;
                    bucket.Add(word);
                }

                // Flush the last line on the page.
                if (bucket.Count > 0)
                    result.Add(ToLine(pageNo, bucket));
            }

            return result;
        }

        /// <summary>Join words on one baseline, using extra spaces where the PDF left a column gap.</summary>
        private static PdfLine ToLine(int page, List<PdfWord> words)
        {
            words.Sort((a, b) => a.X.CompareTo(b.X));
            var text = new StringBuilder();
            for (int i = 0; i < words.Count; i++)
            {
                // Wide gaps become extra spaces so column text stays separable.
                if (i > 0)
                {
                    double gap = words[i].X - (words[i - 1].X + words[i - 1].Width);
                    text.Append(gap > 8 ? "   " : " ");
                }

                text.Append(words[i].Text);
            }

            return new PdfLine(page, words[0].Y, Clean(text.ToString()), words.ToArray());
        }

        /// <summary>Fill vendor code/name when the header text scores high enough against Vendors.</summary>
        private static void MatchVendor(PurchaseInvoiceDraft draft, string hay)
        {
            var best = BestParty(hay, DataFiles.Vendors);
            // Weak matches are more often letterhead noise than a real vendor.
            if (best.Score < 70)
                return;

            draft.VendorCode = best.Hit.Code;
            draft.VendorName = best.Hit.Name;
            // Terms from the vendor record only fill when the PDF did not already name them.
            if (best.Hit.Extra.Length > 0 && draft.Terms.Length == 0)
                draft.Terms = best.Hit.Extra;
        }

        /// <summary>
        /// CRC files these PDFs as CODE - Invoice …; that prefix is a vendor code when
        /// letterhead did not already match a vendor row.
        /// </summary>
        private static void MatchVendorFromFile(PurchaseInvoiceDraft draft)
        {
            // Letterhead already found a vendor: keep it.
            if (draft.VendorCode.Length > 0)
                return;

            string name = Path.GetFileName(draft.FileName) ?? "";
            var match = Regex.Match(name, @"^([A-Za-z]{3,6})(?:-|\s)");
            // Filename does not start with a short vendor code.
            if (!match.Success)
                return;

            string code = match.Groups[1].Value.Trim();
            foreach (var record in DataFiles.VisibleRecords(DataFiles.Vendors))
            {
                // Codes are unique; this prefix is that vendor.
                if (!DataFiles.GetRecord(record, "Code").Trim()
                        .Equals(code, StringComparison.OrdinalIgnoreCase))
                    continue;
                draft.VendorCode = code;
                draft.VendorName = DataFiles.PartyDocumentName(record);
                if (draft.VendorName.Length == 0)
                    draft.VendorName = DataFiles.PartyCompanyName(record);
                if (draft.Terms.Length == 0)
                    draft.Terms = DataFiles.GetRecord(record, "Terms");
                return;
            }
        }

        /// <summary>Use the first letterhead company line when no vendor row matched.</summary>
        private static void FillVendorFromLetterhead(PurchaseInvoiceDraft draft, List<PdfLine> lines)
        {
            // Catalog or filename already filled the vendor.
            if (draft.VendorName.Length > 0 || draft.VendorCode.Length > 0)
                return;

            foreach (var line in lines.Take(16))
            {
                string text = line.Text.Trim();
                // Skip labels, our own name, and short noise.
                if (text.Length < 8 || IsSectionLabel(text) || IsOurCompany(text))
                    continue;
                if (Regex.IsMatch(text, @"\b(information|invoice|bill to|sold to|account|acount|consignee)\b", RegexOptions.IgnoreCase))
                    continue;
                if (Regex.IsMatch(text, @"\d{1,2}[./-]\d{1,2}"))
                    continue;
                if (!Regex.IsMatch(
                        text,
                        @"\b(llc|inc\.?|ltd\.?|co\.|seafoods?|fisheries|logistics|trucking|forwarders|transit)\b",
                        RegexOptions.IgnoreCase))
                    continue;
                draft.VendorName = text;
                return;
            }

            string hint = Path.GetFileName(draft.FileName) ?? "";
            var prefix = Regex.Match(hint, @"^([A-Za-z]{3,6})(?:-|\s)");
            if (prefix.Success)
                draft.VendorName = prefix.Groups[1].Value.ToUpperInvariant();
        }

        /// <summary>Fill customer code/name when Sold To scores high enough against Customers.</summary>
        private static void MatchCustomer(PurchaseInvoiceDraft draft, string hay)
        {
            var best = BestParty(hay, DataFiles.Customers);
            // Weak matches are more often our own letterhead than a customer.
            if (best.Score < 70)
                return;

            draft.CustomerCode = best.Hit.Code;
            draft.CustomerName = best.Hit.Name;
            // Terms from the customer record only fill when the PDF did not already name them.
            if (best.Hit.Extra.Length > 0 && draft.Terms.Length == 0)
                draft.Terms = best.Hit.Extra;
        }

        /// <summary>Score vendors or customers against invoice text, ignoring our own company name.</summary>
        private static (LookupSuggest.Hit Hit, int Score) BestParty(string hay, string table)
        {
            LookupSuggest.Hit best = default;
            int bestScore = 0;
            foreach (var record in DataFiles.VisibleRecords(table))
            {
                string code = DataFiles.GetRecord(record, "Code").Trim();
                string name = DataFiles.PartyCompanyName(record);
                string company = DataFiles.PartyDba(record);
                string document = DataFiles.PartyDocumentName(record);
                // Matching ourselves would flip incoming/outgoing detection.
                if (IsOurCompany(name) || IsOurCompany(company) || IsOurCompany(document))
                    continue;
                int score = 0;
                // A unique party code in the PDF is stronger than a partial name hit.
                if (code.Length >= 3 && ContainsWord(hay, code))
                    score = Math.Max(score, 90 + Math.Min(10, code.Length));
                score = Math.Max(score, NameScore(hay, name));
                score = Math.Max(score, NameScore(hay, company));
                score = Math.Max(score, NameScore(hay, document));
                // Keep the first best score; later ties do not replace it.
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = new LookupSuggest.Hit(
                    code,
                    document.Length > 0 ? document : name,
                    DataFiles.GetRecord(record, "Terms"));
            }

            return (best, bestScore);
        }

        /// <summary>Guess incoming vs issued from where our company name appears, then vendor/customer hits.</summary>
        private static void DetectDirection(
            PurchaseInvoiceDraft draft,
            string header,
            string soldTo,
            string blob)
        {
            int usHeader = OurCompanyScore(header);
            int usSold = OurCompanyScore(soldTo.Length > 0 ? soldTo : blob);
            bool hasVendor = draft.VendorName.Length > 0 || draft.VendorCode.Length > 0;
            bool hasCustomer = draft.CustomerName.Length > 0 || draft.CustomerCode.Length > 0;

            // We are Sold To: this is a vendor invoice we received.
            if (usSold >= 70 && usSold >= usHeader)
                draft.Incoming = true;
            // We appear in the letterhead: we issued the invoice.
            else if (usHeader >= 70 && usHeader > usSold)
                draft.Incoming = false;
            // A vendor hit with no customer is typically incoming.
            else if (hasVendor && !hasCustomer)
                draft.Incoming = true;
            // A customer hit with no vendor is typically outgoing.
            else if (hasCustomer && !hasVendor)
                draft.Incoming = false;
            // Both parties matched: prefer Sold To over letterhead.
            else if (hasVendor && hasCustomer)
                draft.Incoming = usSold >= usHeader;
            // No party or company hit: leave direction unset so Create Invoice can ask.
            else
                draft.Incoming = null;
        }

        /// <summary>Best name-match score of our company aliases against a text block.</summary>
        private static int OurCompanyScore(string hay)
        {
            int best = 0;
            foreach (string name in OurNames())
                best = Math.Max(best, NameScore(hay, name));
            return best;
        }

        /// <summary>True when this party name is Cast Right Catch (or the configured business name).</summary>
        private static bool IsOurCompany(string? name)
        {
            name = (name ?? "").Trim();
            // Short names collide with ordinary words.
            if (name.Length < 4)
                return false;
            foreach (string ours in OurNames())
            {
                // Exact match is our company even when the alias is short.
                if (name.Equals(ours, StringComparison.OrdinalIgnoreCase))
                    return true;
                // Longer aliases can appear inside "Cast Right Catch Co. LLC".
                if (ours.Length >= 8 && name.Contains(ours, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Configured business name plus the default Cast Right Catch aliases.</summary>
        private static IEnumerable<string> OurNames()
        {
            string biz = (AppState.BusinessName ?? "").Trim();
            // Settings can override the printed company name.
            if (biz.Length > 0)
                yield return biz;
            yield return "Cast Right Catch Co.";
            yield return "Cast Right Catch Co";
            yield return "Cast Right Catch";
        }

        /// <summary>Collect a few lines after Sold To / Ship To until the next section header.</summary>
        private static string SectionAfter(List<PdfLine> lines, params string[] labels)
        {
            var sb = new StringBuilder();
            bool grab = false;
            int grabbed = 0;
            foreach (var line in lines)
            {
                // Wait for a Sold To / Ship To label before capturing address lines.
                if (!grab)
                {
                    foreach (string label in labels)
                    {
                        var match = Regex.Match(
                            line.Text,
                            label + @"\s*[:.]?\s*(.*)$",
                            RegexOptions.IgnoreCase);
                        // This line is not the Sold To / Ship To label we are waiting for.
                        if (!match.Success)
                            continue;
                        grab = true;
                        string rest = match.Groups[1].Value.Trim();
                        // Some PDFs put the first address on the same line as the label.
                        if (rest.Length > 0)
                        {
                            sb.AppendLine(rest);
                            grabbed++;
                        }

                        break;
                    }

                    continue;
                }

                // Stop before the next labeled block or the item table.
                if (LooksLikeHeader(line.Text) || IsSectionLabel(line.Text))
                    break;
                // Blank lines after the first address line end the Sold To / Ship To block.
                if (line.Text.Length == 0)
                {
                    // A blank line after address text ends the block.
                    if (grabbed > 0)
                        break;
                    continue;
                }

                sb.AppendLine(line.Text);
                // Address blocks are short; more lines are usually the next section.
                if (++grabbed >= 4)
                    break;
            }

            return sb.ToString().Trim();
        }

        /// <summary>True when a line is a Sold To / Bill To / Terms heading rather than address text.</summary>
        private static bool IsSectionLabel(string text) =>
            Regex.IsMatch(
                text,
                @"^(sold\s*to|bill\s*to|ship\s*to|deliver\s*to|terms|invoice|po\s*#|customer|vendor)\b",
                RegexOptions.IgnoreCase);

        /// <summary>Trim an address block to a few non-empty lines for the form.</summary>
        private static string CleanBlock(string text)
        {
            text = Clean(text);
            // Empty address blocks stay empty rather than becoming a newline.
            if (text.Length == 0)
                return "";
            var lines = text.Replace("\r", "")
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .Take(4);
            return string.Join(Environment.NewLine, lines);
        }

        /// <summary>Score how clearly a party name appears in invoice text.</summary>
        private static int NameScore(string hay, string name)
        {
            name = (name ?? "").Trim();
            // Short names collide with ordinary words on invoices.
            if (name.Length < 4)
                return 0;
            // Whole-name hits score higher than a single token.
            if (ContainsWord(hay, name))
                return 80 + Math.Min(15, name.Length);
            foreach (string part in name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                // Skip "Co", "Inc", and similar tokens that appear on every invoice.
                if (part.Length < 5 || IsNoise(part))
                    continue;
                // A distinctive token from the name is enough for a weak match.
                if (ContainsWord(hay, part))
                    return 72;
            }

            return 0;
        }

        /// <summary>Pull PO, invoice #, terms, and dates from labeled fields in the PDF text.</summary>
        private static void MatchLabels(
            PurchaseInvoiceDraft draft,
            string blob,
            List<PdfLine> lines,
            string fileName)
        {
            draft.Po = FirstCrcPo(blob);
            // Filename is CODE - Invoice … - CRC26-10194.pdf when the page left PO blank.
            if (draft.Po.Length == 0)
                draft.Po = FirstCrcPo(fileName);
            // Labeled PO / Customer PO when neither the page nor the file name had a CRC number.
            if (draft.Po.Length == 0)
            {
                draft.Po = FirstGroup(blob,
                    @"\bCustomer\s+PO\s*[:#]?\s*(?:PO\s*)?([A-Z0-9][A-Z0-9\-_/.]*)",
                    @"\b(?:P\.?\s*O\.?|Purchase\s+Order)(?:\s*(?:#|No\.?|Number))?\s*[:#]?\s*([A-Z0-9][A-Z0-9\-_/.]*)",
                    @"\bOur\s+PO\s*[:#]?\s*([A-Z0-9][A-Z0-9\-_/.]*)",
                    @"\bRLS#\s*([A-Z0-9][A-Z0-9\-_/.]*)");
            }

            draft.InvoiceNumber = WithDigit(FirstGroup(blob,
                @"\bInvoice\s*(?:#|No\.?|Number)?\s*[:#]?\s*([A-Z0-9][A-Z0-9\-_/.]*)",
                @"\bInvoice\s*No\.?\s*.{0,80}?(\d{5,12})",
                @"\bPINV\s*[:#]?\s*([A-Z0-9][A-Z0-9\-_/.]*)"));
            draft.SoNumber = WithDigit(FirstGroup(blob,
                @"\bS\.?O\.?\s*(?:#|No\.?|Number)?\s*[:#]?\s*([A-Z0-9][A-Z0-9\-_/.]*)",
                @"\bSales\s+Order\s*(?:#|No\.?|Number)?\s*[:#]?\s*([A-Z0-9][A-Z0-9\-_/.]*)"));

            string terms = FirstGroup(blob,
                @"\bTerms?\s*[:#]?\s*(NET\s*\d+(?:\s*DAYS?)?)",
                @"\bPayment\s+Terms?\s*[:#]?\s*([A-Z0-9][A-Z0-9 /-]{2,24})",
                @"\bTerms?\s*[:#]?\s*(\d{1,3})\b");
            // Explicit payment terms on the PDF override the vendor-record default.
            if (terms.Length > 0)
            {
                if (Regex.IsMatch(terms, @"^\d+$"))
                    terms = "Net " + terms;
                draft.Terms = terms;
            }

            draft.InvoiceDate = FirstDate(blob, lines,
                @"Invoice\s*Date", @"Inv\.?\s*Date", @"Document\s*Date", @"Date\s+Issued", @"^Date$");
            draft.DueDate = FirstDate(blob, lines, @"Due\s*Date", @"Payment\s*Due", @"Pay\s*By", @"Due\s*On");
            draft.ShipDate = FirstDate(blob, lines,
                @"Ship(?:ment|ping)?\s*Date", @"Shipped", @"Ship\s+On", @"Pickup\s*Date");

            string via = FirstGroup(blob,
                @"\bShip(?:ment)?\s+(?:Via|Method)\s*[:#]?\s*([A-Za-z][A-Za-z0-9 /-]{1,24})",
                @"\bFOB\s*[:#]?\s*(COL(?:LECT)?|DELIVERED|PREPAID)");
            if (via.Length > 0)
                draft.ShipVia = via;

            // Many invoices only print a date in the header with no "Invoice Date" label.
            if (draft.InvoiceDate == null)
            {
                foreach (var line in lines.Take(16))
                {
                    // First parseable date in the header is treated as the invoice date.
                    if (TryFindDate(line.Text, out var date))
                    {
                        draft.InvoiceDate = date;
                        break;
                    }
                }
            }
        }

        /// <summary>Read item rows from a detected table, then fall back to scanning every line.</summary>
        private static void MatchLines(PurchaseInvoiceDraft draft, List<PdfLine> lines)
        {
            var items = LoadItems();
            int header = FindHeader(lines);
            // A column header row is the most reliable way to parse item tables.
            if (header >= 0)
                ReadTable(draft, lines, header, items);

            // Table parse already filled the draft; skip the looser per-line scan.
            if (draft.Lines.Count > 0)
                return;

            foreach (var line in lines)
            {
                // Totals and footer rows are not products.
                if (IsEndRow(line.Text) || IsSkipRow(line.Text))
                    continue;
                var parsed = ParseItemLine(line.Text, items);
                // Keep only rows that looked like a product with qty/price.
                if (parsed != null)
                    draft.Lines.Add(parsed);
            }
        }

        /// <summary>Find the item-table header by counting qty/price/description tokens.</summary>
        private static int FindHeader(List<PdfLine> lines)
        {
            int best = -1;
            int bestHits = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                string text = lines[i].Text;
                // Pair a split header (Quantity on one line, Description on the next).
                if (i + 1 < lines.Count && HeaderHits(lines[i + 1].Text) >= 2)
                    text += " " + lines[i + 1].Text;
                int hits = HeaderHits(text);
                bool enough = hits >= 3 ||
                    (hits >= 2 &&
                     HasToken(text, "description", "desc", "item", "comment", "activity", "charges") &&
                     HasToken(text, "amount", "total", "qty", "quantity", "price", "rate", "charge"));
                // Need several column labels so a lone "Total" line is not treated as the table.
                if (enough && hits > bestHits)
                {
                    bestHits = hits;
                    best = i;
                }
            }

            return best;
        }

        /// <summary>Count how many item-table column kinds appear on a line.</summary>
        private static int HeaderHits(string text)
        {
            int hits = 0;
            if (HasToken(text, "item", "code", "sku", "product", "plu", "activity"))
                hits++;
            if (HasToken(text, "description", "desc", "product", "comment", "charges"))
                hits++;
            if (HasToken(text, "cs", "cases", "ctn", "qty", "quantity", "units", "ordered", "shipped", "required"))
                hits++;
            if (HasToken(text, "lb", "lbs", "weight", "net", "volume"))
                hits++;
            if (HasToken(text, "price", "rate", "cost"))
                hits++;
            if (HasToken(text, "amount", "total", "ext", "charge"))
                hits++;
            return hits;
        }

        /// <summary>Parse item rows under a classified header until totals or a new header.</summary>
        private static void ReadTable(
            PurchaseInvoiceDraft draft,
            List<PdfLine> lines,
            int headerIndex,
            List<ItemHit> items)
        {
            var header = MergeHeaderRow(lines, headerIndex);
            var columns = ClassifyColumns(header);
            int start = headerIndex + 1;
            // The next visual line is the rest of a split header (Quantity / Description).
            if (start < lines.Count && HeaderHits(lines[start].Text) >= 2 &&
                HeaderHits(lines[headerIndex].Text) < 4)
                start++;

            bool hasVolColumn = columns.Any(c => c.Kind == "vol");
            for (int i = start; i < lines.Count; i++)
            {
                var line = lines[i];
                // Skip spacer rows between item lines.
                if (line.Text.Length == 0)
                    continue;
                // Amount due / remit footer ends the item table.
                if (IsEndRow(line.Text))
                    break;
                // Subtotals and tax rows sit between charge groups; skip, do not stop.
                if (IsSkipRow(line.Text))
                    continue;
                // A second header later on the page is a new table we do not join.
                if (i > start + 1 && LooksLikeHeader(line.Text) && HeaderHits(line.Text) >= 3)
                    break;

                // Wrapped description / pack / lot lines belong on the previous product.
                if (draft.Lines.Count > 0 && IsWrapLine(line.Text))
                {
                    ApplyWrap(draft.Lines[^1], line.Text);
                    continue;
                }

                var parsed = ParseByColumns(line, columns, items, hasVolColumn);
                // Column X positions recover rows the free-text parser missed.
                if (parsed == null)
                    parsed = ParseItemLine(line.Text, items);
                // Neither parser recognized a product on this row.
                if (parsed == null)
                    continue;
                // A qty-only row with no product identity is not a line we can save.
                if (parsed.ItemCode.Length == 0 && parsed.Description.Length == 0)
                    continue;
                // Footer / PO-repeat rows are not products.
                if (IsSkipRow(parsed.Description) || IsEndRow(parsed.Description))
                    continue;
                if (Regex.IsMatch((parsed.Description ?? "").Trim(), @"^(n/?a\s*)+$", RegexOptions.IgnoreCase))
                    continue;
                StampPoAndLot(parsed, line.Text);
                InferPackAndCoo(parsed, line.Text);
                draft.Lines.Add(parsed);
            }
        }

        /// <summary>Join a split header so Quantity / Description / Amount share one X map.</summary>
        private static PdfLine MergeHeaderRow(List<PdfLine> lines, int headerIndex)
        {
            var words = lines[headerIndex].Words.ToList();
            if (headerIndex + 1 < lines.Count &&
                HeaderHits(lines[headerIndex + 1].Text) >= 2 &&
                HeaderHits(lines[headerIndex].Text) < 4)
                words.AddRange(lines[headerIndex + 1].Words);
            // No word boxes: keep the original line for the text fallback.
            if (words.Count == 0)
                return lines[headerIndex];
            return ToLine(lines[headerIndex].Page, words);
        }

        /// <summary>Map header words to item/desc/qty/price columns by their X position.</summary>
        private static List<(string Kind, double X)> ClassifyColumns(PdfLine header)
        {
            var columns = new List<(string Kind, double X)>();
            // Page-text fallback lines have no word boxes to classify.
            if (header.Words.Count == 0)
                return columns;

            var words = header.Words.OrderBy(w => w.X).ToList();
            for (int i = 0; i < words.Count; i++)
            {
                string here = words[i].Text.Trim().Trim(':');
                string next = i + 1 < words.Count ? words[i + 1].Text.Trim().Trim(':') : "";
                string kind = ColumnKind(here, next, out bool skipNext);
                // Ignore filler words on the header row.
                if (kind.Length == 0)
                    continue;
                columns.Add((kind, words[i].X));
                // Phrase already consumed the next word (Unit Cost, Lot No).
                if (skipNext)
                    i++;
            }

            return columns;
        }

        /// <summary>Normalize a header token (and optional next word) into a column kind.</summary>
        private static string ColumnKind(string token, string next, out bool skipNext)
        {
            skipNext = false;
            token = token.Trim().Trim('#').ToLowerInvariant();
            next = next.Trim().Trim('#').ToLowerInvariant();
            string pair = (token + " " + next).Trim();
            if (pair is "unit cost" or "unit price" or "unit rate")
            {
                skipNext = true;
                return "price";
            }

            // AQUA: Quantity (LBS) is pounds, not a second case-count column.
            if (pair is "quantity (lbs)" or "qty (lbs)" or "quantity lbs" or "qty lbs"
                or "quantity weight" or "qty weight")
            {
                skipNext = true;
                return "vol";
            }

            if (pair is "line amount")
            {
                skipNext = true;
                return "amount";
            }

            if (pair is "lot no" or "lot number" or "record no")
            {
                skipNext = true;
                return "lot";
            }

            if (pair is "prod of" or "country of" or "origin lbs")
            {
                skipNext = true;
                return "coo";
            }

            if (pair is "gross weight" or "net weight" or "bill-as" or "bill as")
            {
                skipNext = true;
                return "vol";
            }

            if (pair is "charge type" or "unit of")
            {
                skipNext = true;
                return "";
            }

            if (pair is "product id" or "item code")
            {
                skipNext = true;
                return "item";
            }

            return token switch
            {
                "item" or "code" or "sku" or "plu" or "product#" or "item#" or "activity" => "item",
                "description" or "desc" or "product" or "name" or "comment" or "charges" => "desc",
                "cs" or "cases" or "ctn" or "qty" or "quantity" or "ord" or "ordered" or "shipped"
                    or "required" or "units" => "cs",
                "pack" or "size" or "packsize" => "pack",
                "lb" or "lbs" or "(lbs)" or "weight" or "net" or "nw" or "volume" or "kgs" => "vol",
                "price" or "rate" or "cost" => "price",
                "amount" or "total" or "ext" or "extension" or "charge" => "amount",
                "coo" or "origin" or "country" => "coo",
                "lot" => "lot",
                "po" or "po#" => "po",
                _ => ""
            };
        }

        /// <summary>Bucket words into header columns and build a purchase line from those cells.</summary>
        private static PurchaseLine? ParseByColumns(
            PdfLine line,
            List<(string Kind, double X)> columns,
            List<ItemHit> items,
            bool hasVolColumn)
        {
            // No word boxes: parse the joined text instead.
            if (line.Words.Count == 0)
                return ParseItemLine(line.Text, items);

            var buckets = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
            foreach (var word in line.Words)
            {
                string kind = NearestColumn(columns, word.X);
                // Words far from every header column are ignored.
                if (kind.Length == 0)
                    continue;
                // First word in a column starts the cell; later words append.
                if (!buckets.TryGetValue(kind, out var sb))
                {
                    sb = new StringBuilder();
                    buckets[kind] = sb;
                }

                // Space-separate words that land in the same column.
                if (sb.Length > 0)
                    sb.Append(' ');
                sb.Append(word.Text);
            }

            string item = GetBucket(buckets, "item");
            string desc = GetBucket(buckets, "desc");
            // Some layouts put the product name in the item/activity column.
            if (desc.Length == 0 && item.Length > 0 && !LooksLikeItemCode(item))
                desc = item;
            var hit = MatchItem(item, desc, items);
            string csRaw = GetBucket(buckets, "cs");
            string volRaw = GetBucket(buckets, "vol");
            // "17 Cases" / "50 CASE" keep cases; a bare QTY with a per-lb price is pounds.
            SplitQtyUom(csRaw, ref csRaw, ref volRaw);
            var parsed = new PurchaseLine
            {
                ItemCode = hit?.Code ?? (LooksLikeItemCode(item) ? item : ""),
                Description = hit?.Name.Length > 0 ? hit.Name : desc,
                Coo = hit?.Coo.Length > 0 ? hit.Coo : GetBucket(buckets, "coo"),
                PackSize = GetBucket(buckets, "pack"),
                Cases = Qty(csRaw),
                Volume = Qty(volRaw),
                Price = Money(GetBucket(buckets, "price")),
                LotNumber = CleanLot(GetBucket(buckets, "lot")),
                PoNumber = FirstCrcPo(GetBucket(buckets, "po") + " " + line.Text)
            };
            string amount = Money(GetBucket(buckets, "amount"));
            if (amount.Length > 0)
                parsed.TotalCost = amount;
            // Unit cost sometimes lands in the LBS column; money is not pounds.
            string volCell = GetBucket(buckets, "vol");
            if (volCell.Contains('$'))
            {
                if (parsed.Price.Length == 0)
                    parsed.Price = Money(volCell);
                parsed.Volume = "";
            }
            else if (parsed.Volume.Length > 0 && parsed.Price.Length > 0 && parsed.Volume == parsed.Price)
                parsed.Volume = "";
            PromoteQtyToVolume(parsed, hasVolColumn, line.Text);
            FillMissingNumbers(parsed, line.Text, items);
            ExtractLeadingItemCode(parsed);
            // Some invoices only print extension amount; derive price / lb from weight.
            if (parsed.Price.Length == 0 && amount.Length > 0)
            {
                decimal lbs = PurchaseLineRow.ParseNumber(parsed.Volume);
                decimal total = PurchaseLineRow.ParseNumber(amount);
                // Guard against divide-by-zero when the PDF has an amount but no weight.
                if (lbs > 0 && total > 0)
                    parsed.Price = (total / lbs).ToString("0.####", CultureInfo.InvariantCulture);
                // Freight lines often have a lump amount and no pounds.
                else if (total > 0 && lbs <= 0 && parsed.Cases.Length == 0)
                {
                    parsed.Cases = "1";
                    parsed.Price = amount;
                }
            }

            // Need a product identity to save the line.
            if (parsed.ItemCode.Length == 0 && parsed.Description.Length == 0)
                return null;
            // A name with no qty or price is likely a wrapped description, not a new line.
            if (parsed.Volume.Length == 0 && parsed.Cases.Length == 0 &&
                parsed.Price.Length == 0 && amount.Length == 0)
                return null;
            return parsed;
        }

        /// <summary>Assign a word to the nearest header column within 96 PDF units.</summary>
        private static string NearestColumn(List<(string Kind, double X)> columns, double x)
        {
            string kind = "";
            double best = 96;
            foreach (var column in columns)
            {
                double dist = Math.Abs(column.X - x);
                // Farther than the current nearest (or the 48-unit cutoff) is ignored.
                if (dist >= best)
                    continue;
                best = dist;
                kind = column.Kind;
            }

            return kind;
        }

        /// <summary>Parse a free-text invoice row by matching a known item and leftover numbers.</summary>
        private static PurchaseLine? ParseItemLine(string text, List<ItemHit> items)
        {
            var hit = MatchItemInText(text, items);
            string numeric = Regex.Replace(text, @"\b\d{1,2}\s*[xX/-]\s*\d{1,2}\b", " ");
            var numbers = Regex.Matches(numeric, @"(?<![A-Za-z])\$?\d{1,3}(?:,\d{3})*(?:\.\d+)?|\d+\.\d+")
                .Select(match => match.Value.Trim())
                .Where(value => !LooksLikeDateToken(value))
                .Select(value => PurchaseLineRow.ParseNumber(value))
                .Where(n => n > 0 && n < 100000)
                .ToList();
            // Without a known item, a single number is not enough to guess qty and price.
            if (hit == null && numbers.Count < 2)
                return null;

            decimal cs = 0;
            decimal volume = 0;
            decimal price = 0;
            AssignNumbers(numbers, ref cs, ref volume, ref price);
            // Numbers that did not look like volume or price are not a product row.
            if (hit == null && volume == 0 && price == 0)
                return null;

            string desc = hit?.Name ?? "";
            // Use the PDF text minus codes and numbers when the catalog has no name.
            if (desc.Length == 0)
                desc = StripLeadingCode(text, hit?.Code);

            var parsed = new PurchaseLine
            {
                ItemCode = hit?.Code ?? "",
                Description = desc,
                Coo = hit?.Coo ?? "",
                Cases = cs > 0 ? cs.ToString("0.###", CultureInfo.InvariantCulture) : "",
                Volume = volume > 0 ? volume.ToString("0.###", CultureInfo.InvariantCulture) : "",
                Price = price > 0 ? price.ToString("0.####", CultureInfo.InvariantCulture) : ""
            };
            StampPoAndLot(parsed, text);
            InferPackAndCoo(parsed, text);
            return parsed;
        }

        /// <summary>Guess cases, volume, and price from the numbers on an invoice row.</summary>
        private static void AssignNumbers(List<decimal> numbers, ref decimal cs, ref decimal volume, ref decimal price)
        {
            // Nothing to assign when the row had no numeric tokens.
            if (numbers.Count == 0)
                return;

            var copy = numbers.ToList();
            // Four+ numbers: cases, volume, unit price, then extension.
            if (copy.Count >= 4)
            {
                cs = copy[0];
                volume = copy[1];
                price = copy[2];
                return;
            }

            // Three numbers: try cases/volume/price, else volume + extension.
            if (copy.Count == 3)
            {
                // Integer first value in a typical case count, with volume at least as large.
                if (copy[0] == Math.Truncate(copy[0]) && copy[0] <= 400 && copy[1] >= copy[0])
                {
                    cs = copy[0];
                    volume = copy[1];
                    // Large third number is usually extension, not price / lb.
                    price = copy[2] > 200 && copy[1] > 0 ? copy[2] / copy[1] : copy[2];
                    return;
                }

                volume = copy[0];
                // Same extension-vs-price heuristic when cases were not detected.
                price = copy[1] > 200 && copy[0] > 0 ? copy[2] / copy[0] : copy[1];
                return;
            }

            // Two numbers: volume+price or cases+volume.
            if (copy.Count == 2)
            {
                // Larger first value, or a small second value, looks like volume then price.
                if (copy[0] > copy[1] || copy[1] < 80)
                {
                    volume = copy[0];
                    price = copy[1];
                }
                // Small first value, large second: cases then volume.
                else
                {
                    cs = copy[0];
                    volume = copy[1];
                }
            }
            // A single large number is more often pounds than cases.
            else if (copy[0] >= 10)
            {
                volume = copy[0];
            }
            // A single small number is more often a case count.
            else
            {
                cs = copy[0];
            }
        }

        /// <summary>Find a catalog item whose code or long description appears in the row text.</summary>
        private static ItemHit? MatchItemInText(string text, List<ItemHit> items)
        {
            foreach (var item in items)
            {
                // Prefer an exact item-code token over a description phrase.
                if (item.Code.Length >= 3 && ContainsWord(text, item.Code))
                    return item;
            }

            foreach (var item in items)
            {
                // Short descriptions collide with ordinary invoice words.
                if (item.Name.Length >= 8 && ContainsWord(text, item.Name))
                    return item;
            }

            return null;
        }

        /// <summary>Resolve a parsed code or description to a catalog item.</summary>
        private static ItemHit? MatchItem(string code, string desc, List<ItemHit> items)
        {
            // Exact code match wins over fuzzy description.
            if (code.Length > 0)
            {
                foreach (var item in items)
                {
                    // Catalog code must match the parsed cell exactly (case-insensitive).
                    if (item.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                        return item;
                }
            }

            // Short descriptions collide with ordinary invoice words.
            if (desc.Length >= 4)
            {
                ItemHit? best = null;
                int bestScore = 0;
                foreach (var item in items)
                {
                    int score = TextMatch.Score(item.Name, desc);
                    // Keep the first best score; later ties do not replace it.
                    if (score <= bestScore)
                        continue;
                    bestScore = score;
                    best = item;
                }

                // Weak description scores are more often a different product.
                if (bestScore >= 70)
                    return best;
            }

            return null;
        }

        /// <summary>Load item-code catalog hits, longest codes first so prefixes do not steal matches.</summary>
        private static List<ItemHit> LoadItems()
        {
            var list = new List<ItemHit>();
            foreach (var record in DataFiles.VisibleRecords(DataFiles.ItemCodes))
            {
                string code = DataFiles.GetRecord(record, "Code").Trim();
                string description = DataFiles.GetRecord(record, "Description").Trim();
                // Species is the fallback label when Description is blank.
                if (description.Length == 0)
                    description = DataFiles.GetRecord(record, "Species").Trim();
                // An item with no code and no name cannot be matched.
                if (code.Length == 0 && description.Length == 0)
                    continue;
                list.Add(new ItemHit(code, description, DataFiles.GetRecord(record, "COO").Trim()));
            }

            list.Sort((a, b) => b.Code.Length.CompareTo(a.Code.Length));
            return list;
        }

        /// <summary>Find a date after one of the given labels, then on a line that contains the label.</summary>
        private static DateTime? FirstDate(string blob, List<PdfLine> lines, params string[] labels)
        {
            foreach (string label in labels)
            {
                var match = Regex.Match(
                    blob,
                    label + @"\s*[:#]?\s*(\d{1,2}[./-]\d{1,2}[./-]\d{2,4})",
                    RegexOptions.IgnoreCase);
                // Label + date in the blob is the most reliable invoice/due/ship date.
                if (match.Success && NumericDateBox.TryParseCell(match.Groups[1].Value, out var dated))
                    return dated;
            }

            for (int i = 0; i < lines.Count; i++)
            {
                // Label and date are often on the same visual line with extra words between.
                if (!labels.Any(label => Regex.IsMatch(lines[i].Text, label, RegexOptions.IgnoreCase)))
                    continue;
                // Date on the same visual line as the label, with extra words between.
                if (TryFindDate(lines[i].Text, out var dated))
                    return dated;
                // Rally-style headers put "Date" on one line and "Nov 16,2026" on the next.
                if (i + 1 < lines.Count && TryFindDate(lines[i + 1].Text, out dated))
                    return dated;
            }

            return null;
        }

        /// <summary>Parse the first date token: numeric, month-name, or 08-Nov-26.</summary>
        private static bool TryFindDate(string text, out DateTime date)
        {
            date = default;
            foreach (Match match in Regex.Matches(text, @"\b\d{1,2}[./-]\d{1,2}[./-]\d{2,4}\b"))
            {
                // First token that parses as a real date wins; skip 99/99/99 junk.
                if (NumericDateBox.TryParseCell(match.Value, out date))
                    return true;
            }

            var monthName = Regex.Match(
                text,
                @"\b(?:Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:t(?:ember)?)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)\s+\d{1,2},?\s*\d{4}\b",
                RegexOptions.IgnoreCase);
            if (monthName.Success &&
                DateTime.TryParse(monthName.Value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AllowWhiteSpaces, out date))
                return true;

            var dayMonth = Regex.Match(
                text,
                @"\b\d{1,2}[- ](?:Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:t(?:ember)?)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)[- ]\d{2,4}\b",
                RegexOptions.IgnoreCase);
            if (dayMonth.Success &&
                DateTime.TryParse(dayMonth.Value.Replace("-", " "), CultureInfo.InvariantCulture,
                    DateTimeStyles.AllowWhiteSpaces, out date))
                return true;

            return false;
        }

        /// <summary>First CRC26-10194-style PO in the text, used as the purchase key.</summary>
        private static string FirstCrcPo(string? text)
        {
            var match = Regex.Match(text ?? "", @"\bCRC?\d{2}-\d+[A-Z]?\b", RegexOptions.IgnoreCase);
            if (!match.Success)
                return "";
            string value = match.Value.ToUpperInvariant();
            // Filenames sometimes use CR26-10217 for a CRC26 PO.
            if (value.StartsWith("CR", StringComparison.Ordinal) &&
                !value.StartsWith("CRC", StringComparison.Ordinal))
                value = "CRC" + value[2..];
            return value;
        }

        /// <summary>True when a numeric token looks like a catalog/product code, not a quantity.</summary>
        private static bool LooksLikeItemCode(string value)
        {
            value = (value ?? "").Trim();
            return value.Length >= 4 &&
                   Regex.IsMatch(value, @"^[A-Z0-9][A-Z0-9\-]{2,}$", RegexOptions.IgnoreCase) &&
                   !Regex.IsMatch(value, @"^\d+[.,]\d+$");
        }

        /// <summary>Pull CASE/LBS off a qty cell so 50 CASE stays cases and 700 LBS becomes volume.</summary>
        private static void SplitQtyUom(string raw, ref string csRaw, ref string volRaw)
        {
            var match = Regex.Match(
                raw ?? "",
                @"^(\d[\d,.]*)\s*(cases?|cs|ctn|pallets?)?\s*$",
                RegexOptions.IgnoreCase);
            if (!match.Success)
                return;
            csRaw = match.Groups[1].Value;
            string uom = match.Groups[2].Value;
            if (uom.StartsWith("pallet", StringComparison.OrdinalIgnoreCase) && volRaw.Length == 0)
                csRaw = match.Groups[1].Value;
        }

        /// <summary>
        /// Seafood invoices often print pounds in QTY with no weight column.
        /// Keep a small integer next to CASE as cases; otherwise treat it as volume.
        /// </summary>
        private static void PromoteQtyToVolume(PurchaseLine parsed, bool hasVolColumn, string rowText)
        {
            // A real weight column already holds pounds.
            if (hasVolColumn && parsed.Volume.Length > 0)
                return;
            decimal cs = PurchaseLineRow.ParseNumber(parsed.Cases);
            decimal vol = PurchaseLineRow.ParseNumber(parsed.Volume);
            decimal price = PurchaseLineRow.ParseNumber(parsed.Price);
            // Volume already filled from an LBS cell.
            if (vol > 0)
                return;
            // "50 CASE" is a case count even when a per-lb price is on the same row.
            if (Regex.IsMatch(rowText ?? "", @"\b(cases?|cs|ctn)\b", RegexOptions.IgnoreCase))
                return;
            // Per-lb price with a larger qty: that qty is pounds (PENI 162 @ 12.25).
            if (cs > 0 && parsed.Volume.Length == 0 && (cs > 80 || (price > 0 && price < 80)))
            {
                parsed.Volume = parsed.Cases;
                if (cs > 80 || cs != Math.Truncate(cs))
                    parsed.Cases = "";
            }
        }

        /// <summary>True when this line continues the previous product (pack, MSC, lot, PO).</summary>
        private static bool IsWrapLine(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0)
                return false;
            // A new product/charge row has its own money or case count.
            if (Regex.IsMatch(text, @"\$\s*\d"))
                return false;
            if (Regex.IsMatch(text, @"\b\d{1,4}\s+CASE\b", RegexOptions.IgnoreCase))
                return false;
            if (Regex.IsMatch(text, @"^\d{4,}\b"))
                return false;
            if (Regex.IsMatch(text, @"\d{1,3}(?:,\d{3})+\.\d{2}\s*$"))
                return false;
            // Another table header is not a wrap of the last product.
            if (HeaderHits(text) >= 2)
                return false;
            if (Regex.IsMatch(
                    text,
                    @"\b(all fresh|important:|all claims|liability|chain of custody|overdue accounts)\b",
                    RegexOptions.IgnoreCase))
                return false;
            return text.Length < 90 ||
                   Regex.IsMatch(
                       text,
                       @"\b(product of|msc|lb|lbs|po#|rls#|ord#|p/u:|lot)\b",
                       RegexOptions.IgnoreCase);
        }

        /// <summary>Append wrap text onto the last product and pick up pack, COO, lot, and PO.</summary>
        private static void ApplyWrap(PurchaseLine line, string text)
        {
            StampPoAndLot(line, text);
            InferPackAndCoo(line, text);
            string extra = Clean(text);
            // Empty wrap (rare) should not add a blank description line.
            if (extra.Length == 0)
                return;
            if (line.Description.Length == 0)
                line.Description = extra;
            else if (line.Description.IndexOf(extra, StringComparison.OrdinalIgnoreCase) < 0)
                line.Description = line.Description + " " + extra;
        }

        /// <summary>Copy a CRC PO or lot token from row text onto the line when still blank.</summary>
        private static void StampPoAndLot(PurchaseLine line, string text)
        {
            if (line.PoNumber.Length == 0)
                line.PoNumber = FirstCrcPo(text);
            if (line.LotNumber.Length == 0)
                line.LotNumber = CleanLot(text);
        }

        /// <summary>Lot tokens look like CM26110542, not pack size or description fragments.</summary>
        private static string CleanLot(string? text)
        {
            var lot = Regex.Match(
                text ?? "",
                @"\b([A-Z]{2,}\d{5,})\b",
                RegexOptions.IgnoreCase);
            if (!lot.Success)
                return "";
            string value = lot.Groups[1].Value.ToUpperInvariant();
            return value.StartsWith("CRC", StringComparison.Ordinal) ? "" : value;
        }

        /// <summary>Read pack size (10/20, 3-4, 15X10) and origin country from row text.</summary>
        private static void InferPackAndCoo(PurchaseLine line, string text)
        {
            if (line.PackSize.Length == 0 || Regex.IsMatch(line.PackSize, @"[A-Za-z]"))
            {
                var xPack = Regex.Match(text, @"\b(\d{1,2}\s*[xX]\s*\d{1,2})\b");
                var hyphen = Regex.Match(text, @"\b(\d{1,2}\s*-\s*\d{1,2})\b");
                var slash = Regex.Match(text, @"\b(\d{1,2})/(\d{1,2})\b");
                if (xPack.Success)
                    line.PackSize = Regex.Replace(xPack.Groups[1].Value, @"\s+", "");
                else if (hyphen.Success)
                    line.PackSize = Regex.Replace(hyphen.Groups[1].Value, @"\s+", "");
                else if (slash.Success &&
                         int.TryParse(slash.Groups[1].Value, out int a) &&
                         int.TryParse(slash.Groups[2].Value, out int b) &&
                         a >= 4 && b >= a && b <= 80)
                    line.PackSize = a + "/" + b;
                else if (Regex.IsMatch(line.PackSize, @"[A-Za-z]"))
                    line.PackSize = "";
            }

            if (line.Coo.Length == 0)
            {
                var coo = Regex.Match(
                    text,
                    @"\b(?:product of\s+)?(CHILE|CANADA|NORWAY|SCOTLAND|ICELAND|ALASKA|USA|UNITED STATES)\b",
                    RegexOptions.IgnoreCase);
                if (coo.Success)
                    line.Coo = coo.Groups[1].Value.ToUpperInvariant();
            }
        }

        /// <summary>Return the first regex capture that is not a noise word such as Invoice or Date.</summary>
        private static string FirstGroup(string blob, params string[] patterns)
        {
            foreach (string pattern in patterns)
            {
                foreach (Match match in Regex.Matches(blob, pattern, RegexOptions.IgnoreCase))
                {
                    string value = match.Groups[1].Value.Trim().TrimEnd('.', ',');
                    // Skip captures that are just the label itself or a nearby heading.
                    if (value.Length >= 3 && !IsNoise(value) && !LooksLikePhone(value))
                        return value;
                }
            }

            return "";
        }

        /// <summary>Phrase match for multi-word names; whole-word match for codes.</summary>
        private static bool ContainsWord(string hay, string needle)
        {
            // Blank hay or needle cannot be a word match.
            if (string.IsNullOrWhiteSpace(hay) || string.IsNullOrWhiteSpace(needle))
                return false;
            // Multi-word names should not require word-boundary regex around every token.
            if (needle.Contains(' ', StringComparison.Ordinal))
                return hay.Contains(needle, StringComparison.OrdinalIgnoreCase);
            return Regex.IsMatch(hay, @"\b" + Regex.Escape(needle) + @"\b", RegexOptions.IgnoreCase);
        }

        /// <summary>True when any of the tokens appears as a whole word.</summary>
        private static bool HasToken(string text, params string[] tokens)
        {
            foreach (string token in tokens)
            {
                // Any matching column word is enough to count that header kind.
                if (ContainsWord(text, token))
                    return true;
            }

            return false;
        }

        /// <summary>True when a line looks like an item-table header rather than a product row.</summary>
        private static bool LooksLikeHeader(string text) =>
            HasToken(text, "description") && HasToken(text, "item", "code", "product");

        /// <summary>True when a line is the invoice footer (amount due / remit), ending the item table.</summary>
        private static bool IsEndRow(string text)
        {
            return Regex.IsMatch(
                text,
                @"\b(amount due|balance due|total due|invoice total|grand total|total incl|total us|total usd|total weight|please detach|please return|remit to|ways to pay|invoice comments|thank you|remittance|payment options|file information)\b",
                RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// AQUA-style rows print a package total (50 CASE at $7.25) then lot splits
        /// (22 / 809.7 lb and 28 / 998.12 lb) with no unit cost. Keep the splits, copy
        /// the parent price, and drop the package-total row.
        /// </summary>
        private static void ExpandPackageSplits(PurchaseInvoiceDraft draft)
        {
            if (draft.Lines.Count < 2)
                return;

            var kept = new List<PurchaseLine>();
            for (int i = 0; i < draft.Lines.Count; i++)
            {
                var line = draft.Lines[i];
                if (!IsPackageParent(line))
                {
                    kept.Add(line);
                    continue;
                }

                var kids = new List<PurchaseLine>();
                int j = i + 1;
                while (j < draft.Lines.Count && IsPackageChild(line, draft.Lines[j]))
                {
                    var child = draft.Lines[j];
                    if (child.Price.Length == 0)
                        child.Price = line.Price;
                    if (child.PackSize.Length == 0)
                        child.PackSize = line.PackSize;
                    if (child.ItemCode.Length == 0)
                        child.ItemCode = line.ItemCode;
                    if (child.Description.Length == 0)
                        child.Description = line.Description;
                    if (child.PoNumber.Length == 0)
                        child.PoNumber = line.PoNumber;
                    kids.Add(child);
                    j++;
                }

                if (kids.Count > 0)
                {
                    decimal parentCs = PurchaseLineRow.ParseNumber(line.Cases);
                    decimal kidCs = 0;
                    foreach (var kid in kids)
                        kidCs += PurchaseLineRow.ParseNumber(kid.Cases);
                    if (parentCs > 0 && kidCs > 0)
                    {
                        draft.PackageExpected = parentCs;
                        draft.PackageFound = kidCs;
                    }

                    decimal parentAmount = PurchaseLineRow.ParseNumber(line.TotalCost);
                    if (parentAmount > 0 && draft.InvoiceTotal == null)
                        draft.InvoiceTotal = parentAmount;

                    kept.AddRange(kids);
                    i = j - 1;
                }
                else
                    kept.Add(line);
            }

            draft.Lines.Clear();
            draft.Lines.AddRange(kept);
        }

        /// <summary>New Purchase has no lot column; keep the vendor lot on the description so splits stay distinct.</summary>
        private static void AppendLotToDescription(PurchaseInvoiceDraft draft)
        {
            foreach (var line in draft.Lines)
            {
                if (line.LotNumber.Length == 0)
                    continue;
                if (line.Description.IndexOf(line.LotNumber, StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                line.Description = (line.Description + " " + line.LotNumber).Trim();
            }
        }

        /// <summary>True when this row is a package total: cases and unit cost, no lot or pounds.</summary>
        private static bool IsPackageParent(PurchaseLine line)
        {
            decimal cs = PurchaseLineRow.ParseNumber(line.Cases);
            decimal vol = PurchaseLineRow.ParseNumber(line.Volume);
            decimal price = PurchaseLineRow.ParseNumber(line.Price);
            return cs > 0 &&
                   price > 0 &&
                   vol <= 0 &&
                   string.IsNullOrWhiteSpace(line.LotNumber);
        }

        /// <summary>True when this row is a lot/weight split of the package-total row above it.</summary>
        private static bool IsPackageChild(PurchaseLine parent, PurchaseLine child)
        {
            decimal cs = PurchaseLineRow.ParseNumber(child.Cases);
            decimal vol = PurchaseLineRow.ParseNumber(child.Volume);
            decimal price = PurchaseLineRow.ParseNumber(child.Price);
            decimal parentPrice = PurchaseLineRow.ParseNumber(parent.Price);
            if (cs <= 0)
                return false;
            if (price > 0 && parentPrice > 0 && Math.Abs(price - parentPrice) > 0.0001m)
                return false;
            if (string.IsNullOrWhiteSpace(child.LotNumber) && vol <= 0)
                return false;
            return SameProduct(parent, child);
        }

        /// <summary>True when two rows are the same fish, ignoring pack-size and lot text.</summary>
        private static bool SameProduct(PurchaseLine a, PurchaseLine b)
        {
            if (a.ItemCode.Length > 0 &&
                b.ItemCode.Length > 0 &&
                a.ItemCode.Equals(b.ItemCode, StringComparison.OrdinalIgnoreCase))
                return true;

            string da = ProductKey(a.Description);
            string db = ProductKey(b.Description);
            if (da.Length < 8 || db.Length < 8)
                return false;
            if (da.StartsWith(db, StringComparison.Ordinal) ||
                db.StartsWith(da, StringComparison.Ordinal))
                return true;
            return TextMatch.Score(a.Description, b.Description) >= 70;
        }

        /// <summary>Letters-only description used to match a package total to its lot splits.</summary>
        private static string ProductKey(string? desc)
        {
            string text = Regex.Replace(desc ?? "", @"\b\d+\s*-\s*\d+\b", " ");
            text = Regex.Replace(text, @"\bx\s*\d+\s*lbs?\b", " ", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"[^A-Za-z]+", " ");
            return Regex.Replace(text, @"\s+", " ").Trim().ToLowerInvariant();
        }

        /// <summary>Read the invoice total from Total Incl. Tax, then other total labels, then Subtotal.</summary>
        private static void CaptureInvoiceTotal(PurchaseInvoiceDraft draft, List<PdfLine> lines)
        {
            decimal? labeled = null;
            decimal? subtotal = null;
            foreach (var line in lines)
            {
                decimal? money = LastMoney(line.Text);
                if (money == null)
                    continue;
                if (Regex.IsMatch(
                        line.Text,
                        @"\b(total\s+incl|invoice\s+total|grand\s+total|amount\s+due|total\s+due|total\s+usd)\b",
                        RegexOptions.IgnoreCase))
                    labeled = money;
                else if (Regex.IsMatch(line.Text, @"\bsubtotal\b", RegexOptions.IgnoreCase))
                    subtotal = money;
            }

            draft.InvoiceTotal = labeled ?? subtotal;
        }

        /// <summary>Last $ amount on a visual line, so a label plus total still yields the total.</summary>
        private static decimal? LastMoney(string text)
        {
            decimal? last = null;
            foreach (Match match in Regex.Matches(
                         text ?? "",
                         @"\$\s*(\d{1,3}(?:,\d{3})*(?:\.\d+)?|\d+\.\d+)"))
            {
                decimal n = PurchaseLineRow.ParseNumber(match.Groups[1].Value);
                if (n > 0)
                    last = n;
            }

            return last;
        }

        /// <summary>
        /// Compare imported line amounts (pounds × unit cost) to the invoice total, and
        /// package splits to the parent case count. A mismatch is a review warning, not a parse error.
        /// </summary>
        private static void CheckLineTotals(PurchaseInvoiceDraft draft)
        {
            decimal lineSum = 0;
            foreach (var line in draft.Lines)
            {
                decimal vol = PurchaseLineRow.ParseNumber(line.Volume);
                decimal price = PurchaseLineRow.ParseNumber(line.Price);
                if (vol > 0 && price > 0)
                    lineSum += vol * price;
            }

            draft.LinesTotal = lineSum;
            var parts = new List<string>();
            if (draft.PackageExpected is decimal expectedCs &&
                draft.PackageFound is decimal foundCs &&
                Math.Abs(expectedCs - foundCs) > 0.001m)
            {
                parts.Add(
                    "Package counts (" +
                    foundCs.ToString("0.###", CultureInfo.InvariantCulture) +
                    ") do not add up to " +
                    expectedCs.ToString("0.###", CultureInfo.InvariantCulture) +
                    ".");
            }

            if (draft.InvoiceTotal is decimal invoiceTotal && invoiceTotal > 0 && lineSum > 0)
            {
                decimal roundedLines = decimal.Round(lineSum, 2, MidpointRounding.AwayFromZero);
                decimal roundedInvoice = decimal.Round(invoiceTotal, 2, MidpointRounding.AwayFromZero);
                if (Math.Abs(roundedLines - roundedInvoice) > 0.05m)
                {
                    parts.Add(
                        "Line totals " + MoneyFormat.Display(roundedLines) +
                        " do not match the invoice total " + MoneyFormat.Display(roundedInvoice) +
                        ".");
                }
            }

            if (parts.Count == 0)
                return;
            draft.TotalsMismatch = true;
            draft.ReviewMessage = string.Join(" ", parts) + " Double-check the work.";
        }

        /// <summary>Warn after import when package counts or line totals do not match the PDF.</summary>
        internal static void WarnIfTotalsMismatch(IWin32Window? owner, PurchaseInvoiceDraft draft)
        {
            if (string.IsNullOrWhiteSpace(draft.ReviewMessage))
                return;
            MessageBox.Show(
                owner,
                draft.ReviewMessage,
                "Import Invoice PDF",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        /// <summary>True when a line is a subtotal, tax, or page footer that is not a product.</summary>
        private static bool IsSkipRow(string text)
        {
            return Regex.IsMatch(
                text,
                @"\b(subtotal|sub total|total charges|total tax|miscellaneous|gst|hst|vat|thank you|page\s+\d|customer po|overdue accounts|chain of custody|certification code)\b",
                RegexOptions.IgnoreCase);
        }

        /// <summary>True for generic invoice words that should not be treated as a PO or party name.</summary>
        private static bool IsNoise(string value)
        {
            value = (value ?? "").Trim();
            if (value.Length == 0)
                return true;
            return value.Equals("date", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("invoice", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("total", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("page", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("no", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("number", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("box", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("cast", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("bill", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("sold", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("ship", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("to", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("from", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("order", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("source", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("miami", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("rally", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("llc", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("inc", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("net", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("fob", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("col", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("ld", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("urce", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("were", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("description", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("n/a", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when a capture is a phone number rather than an invoice or PO number.</summary>
        private static bool LooksLikePhone(string value) =>
            Regex.IsMatch(value, @"^\d{3}-\d{3,4}-\d{4}$");

        /// <summary>True when a numeric token is a dated year, not a pack size like 10/20.</summary>
        private static bool LooksLikeDateToken(string value) =>
            Regex.IsMatch(value, @"^\d{1,2}[./-]\d{1,2}[./-]\d{2,4}$");

        /// <summary>Remove a known item code and numbers so leftover text can be used as description.</summary>
        private static string StripLeadingCode(string text, string? code)
        {
            // Drop a known item code so leftover text can be used as description.
            if (!string.IsNullOrWhiteSpace(code))
                text = Regex.Replace(text, @"\b" + Regex.Escape(code) + @"\b", "", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"\$?\d[\d,]*\.?\d*", " ");
            return Clean(text);
        }

        /// <summary>Joined text for one classified column, or empty when that column was not filled.</summary>
        private static string GetBucket(Dictionary<string, StringBuilder> buckets, string kind) =>
            buckets.TryGetValue(kind, out var sb) ? Clean(sb.ToString()) : "";

        /// <summary>Format a parsed quantity, leaving zero as blank.</summary>
        private static string Qty(string value)
        {
            decimal n = FirstNumber(value);
            return n == 0 ? "" : n.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>Format a parsed money/rate cell, leaving zero as blank.</summary>
        private static string Money(string value)
        {
            decimal n = FirstNumber(value);
            return n == 0 ? "" : n.ToString("0.####", CultureInfo.InvariantCulture);
        }

        /// <summary>First numeric token in a cell, so "12.000 12.000" still yields 12.</summary>
        private static decimal FirstNumber(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return 0;
            var match = Regex.Match(value, @"\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+\.\d+|\d+");
            return match.Success ? PurchaseLineRow.ParseNumber(match.Value) : 0;
        }

        /// <summary>When columns missed qty/price, copy them from the free-text parse of the same row.</summary>
        private static void FillMissingNumbers(PurchaseLine parsed, string text, List<ItemHit> items)
        {
            if (parsed.Cases.Length > 0 && parsed.Volume.Length > 0 && parsed.Price.Length > 0)
                return;
            var loose = ParseItemLine(text, items);
            // Free-text parse did not see numbers either.
            if (loose == null)
                return;
            if (parsed.Cases.Length == 0)
                parsed.Cases = loose.Cases;
            if (parsed.Volume.Length == 0 &&
                PurchaseLineRow.ParseNumber(loose.Volume) < 100000 &&
                !(loose.Volume == parsed.Cases &&
                  Regex.IsMatch(text, @"\b(cases?|cs)\b", RegexOptions.IgnoreCase)))
                parsed.Volume = loose.Volume;
            if (parsed.Price.Length == 0)
                parsed.Price = loose.Price;
            if (parsed.ItemCode.Length == 0)
                parsed.ItemCode = loose.ItemCode;
        }

        /// <summary>Invoice / SO captures without a digit are nearby words, not numbers.</summary>
        private static string WithDigit(string value) =>
            value.Any(char.IsDigit) ? value : "";

        /// <summary>LION-style rows start with a 5+ digit product id before the description.</summary>
        private static void ExtractLeadingItemCode(PurchaseLine parsed)
        {
            if (parsed.ItemCode.Length > 0)
                return;
            var match = Regex.Match(parsed.Description ?? "", @"^\s*(\d{5,})\b");
            if (!match.Success)
                return;
            parsed.ItemCode = match.Groups[1].Value;
            parsed.Description = Clean((parsed.Description ?? "")[match.Length..]);
        }

        /// <summary>Strip control characters and collapse whitespace from PDF-extracted text.</summary>
        private static string Clean(string? text)
        {
            // Null/whitespace PDF text becomes empty so callers can skip it.
            if (string.IsNullOrWhiteSpace(text))
                return "";
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                // PDF text can include NULs and other controls that break later regex.
                if (c == '\0' || char.IsControl(c))
                    continue;
                sb.Append(c == '\u00A0' ? ' ' : c);
            }

            return Regex.Replace(sb.ToString(), @"[ \t]+", " ").Trim();
        }

        /// <summary>One PDF word with its page coordinates.</summary>
        private readonly record struct PdfWord(string Text, double X, double Y, double Width);
        /// <summary>Visual line of words on a PDF page.</summary>
        private readonly record struct PdfLine(int Page, double Y, string Text, IReadOnlyList<PdfWord> Words);
        /// <summary>Catalog item used while matching invoice rows.</summary>
        private sealed record ItemHit(string Code, string Name, string Coo);
    }

    /// <summary>Parsed vendor/customer invoice waiting for review on New Purchase or Create Invoice.</summary>
    internal sealed class PurchaseInvoiceDraft
    {
        public string FileName { get; set; } = "";
        public byte[] Pdf { get; set; } = Array.Empty<byte>();
        public bool HasText { get; set; }
        public string? Error { get; set; }
        public string Po { get; set; } = "";
        public string InvoiceNumber { get; set; } = "";
        public string VendorCode { get; set; } = "";
        public string VendorName { get; set; } = "";
        public string CustomerCode { get; set; } = "";
        public string CustomerName { get; set; } = "";
        public string SoldTo { get; set; } = "";
        public string ShipTo { get; set; } = "";
        public string SoNumber { get; set; } = "";
        public string ShipVia { get; set; } = "";
        public bool? Incoming { get; set; }
        public string Terms { get; set; } = "";
        public DateTime? InvoiceDate { get; set; }
        public DateTime? DueDate { get; set; }
        public DateTime? ShipDate { get; set; }
        public decimal? InvoiceTotal { get; set; }
        public decimal? LinesTotal { get; set; }
        public decimal? PackageExpected { get; set; }
        public decimal? PackageFound { get; set; }
        public bool TotalsMismatch { get; set; }
        public string? ReviewMessage { get; set; }
        public List<PurchaseLine> Lines { get; } = new();
    }
}
