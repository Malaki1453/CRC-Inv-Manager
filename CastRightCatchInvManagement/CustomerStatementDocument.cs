using System.Globalization;

namespace CastRightCatchInvManagement
{
    /// <summary>
    /// CRC letterhead statement of a customer's open invoices, matching the
    /// open-account section of the invoice email (past-due rows in red).
    /// </summary>
    internal static class CustomerStatementDocument
    {
        private const float RowH = 18f;
        private const float FooterY = 748f;
        private const float TableLeft = 36f;
        private const float TableWidth = 540f;

        /// <summary>Draw the statement and open it in the in-app viewer.</summary>
        public static void Show(Dictionary<string, string> customer)
        {
            if (!TableAccess.Can(TableAccess.Invoices))
            {
                MessageBox.Show(
                    "This account can only view customers.",
                    "Statement",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var open = InvoiceMail.OpenInvoicesForCustomer(customer);
            if (open.Count == 0)
            {
                MessageBox.Show(
                    "There are no open invoices to put on a statement.",
                    "Statement",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            byte[] pdf = Draw(customer, open);
            string name = DataFiles.PartyDocumentName(customer).Trim();
            if (name.Length == 0)
                name = DataFiles.GetRecord(customer, "Code").Trim();
            if (name.Length == 0)
                name = "Customer";
            string title = "Statement — " + name;
            DataFiles.OpenGeneratedPdf(pdf, PdfFile.Sanitize(title + ".pdf"), title);
        }

        /// <summary>Letterhead, balances, invoice table, and total. Extra invoices continue on later pages.</summary>
        private static byte[] Draw(
            Dictionary<string, string> customer,
            List<Dictionary<string, string>> open)
        {
            decimal openTotal = 0m;
            decimal pastDueTotal = 0m;
            foreach (var row in open)
            {
                decimal due = DataFiles.InvoiceOutstanding(row);
                openTotal += due;
                if (InvoiceMail.IsPastDue(row))
                    pastDueTotal += due;
            }

            var pages = new List<PdfDraw>();
            PdfDraw g = NewPage(customer, pages.Count, openTotal, pastDueTotal, out float y);
            y = DrawTableHeader(g, y);
            int rowIndex = 0;

            foreach (var invoice in open)
            {
                if (y + RowH > FooterY - 80)
                {
                    DrawFooter(g);
                    pages.Add(g);
                    g = NewPage(customer, pages.Count, openTotal, pastDueTotal, out y);
                    y = DrawTableHeader(g, y);
                }

                DrawInvoiceRow(g, y, invoice, rowIndex++);
                y += RowH;
            }

            if (y + 90 > FooterY)
            {
                DrawFooter(g);
                pages.Add(g);
                g = NewPage(customer, pages.Count, openTotal, pastDueTotal, out y);
            }

            y += 8;
            DrawTotalRow(g, y, openTotal);
            y += RowH + 12;
            y = g.TextFlow(
                PdfLetterhead.Left,
                y,
                "Please provide a payment status update and anticipated payment dates for the past-due invoices. If any payments have already been issued, please provide the corresponding remittance details.",
                8,
                false,
                Theme.Ink,
                TableWidth,
                12);
            DrawFooter(g);
            pages.Add(g);

            if (pages.Count > 1)
            {
                for (int i = 0; i < pages.Count; i++)
                    pages[i].TextRight(
                        PdfLetterhead.Right,
                        776,
                        "Page " + (i + 1) + " of " + pages.Count,
                        7,
                        false,
                        Theme.Muted);
            }

            return PdfDraw.Combine(pages);
        }

        /// <summary>Letterhead, title, customer block, and balances. Continuation pages skip the address.</summary>
        private static PdfDraw NewPage(
            Dictionary<string, string> customer,
            int pageIndex,
            decimal openTotal,
            decimal pastDueTotal,
            out float y)
        {
            var g = new PdfDraw();
            y = PdfLetterhead.Draw(g, brand: true, email: PdfLetterhead.InvoiceEmail);
            string heading = "STATEMENT OF ACCOUNT";
            if (pageIndex > 0)
                heading += " (CONTINUED)";
            PdfLetterhead.TitleBar(g, y, heading);
            y += 28;
            string name = DataFiles.PartyDocumentName(customer);
            string code = DataFiles.GetRecord(customer, "Code").Trim();
            y = PdfFieldFlow.Pair(
                g, y,
                "Customer:", name,
                "Customer Code:", code);
            if (pageIndex == 0)
            {
                y = PdfFieldFlow.Pair(
                    g, y,
                    "Address:", DataFiles.GetRecord(customer, "Address").Trim(),
                    "Statement Date:", DateTime.Today.ToString("MM/dd/yy", CultureInfo.InvariantCulture));
                y += 10;
                g.Text(
                    PdfLetterhead.Left,
                    y,
                    "Current Open Account Balance: " + MoneyFormat.Display(openTotal),
                    10,
                    true,
                    Theme.Ink);
                y += 16;
                g.Text(
                    PdfLetterhead.Left,
                    y,
                    "Total Past-Due Balance: " + MoneyFormat.Display(pastDueTotal),
                    10,
                    true,
                    pastDueTotal > 0 ? InvoiceMail.PastDueInk : Theme.Ink);
                y += 18;
            }

            y += 8;
            return g;
        }

        /// <summary>Navy column strip matching the email table.</summary>
        private static float DrawTableHeader(PdfDraw g, float y)
        {
            g.Fill(TableLeft, y, TableWidth, 16, Theme.Navy);
            g.Text(42, y + 11, "INVOICE #", 6.5f, true, Theme.Cream);
            g.Text(160, y + 11, "DUE DATE", 6.5f, true, Theme.Cream);
            g.TextRight(420, y + 11, "OPEN BALANCE", 6.5f, true, Theme.Cream);
            g.Text(448, y + 11, "STATUS", 6.5f, true, Theme.Cream);
            return y + 16;
        }

        /// <summary>One open invoice; past-due rows use the email red.</summary>
        private static void DrawInvoiceRow(
            PdfDraw g,
            float y,
            Dictionary<string, string> invoice,
            int rowIndex)
        {
            bool pastDue = InvoiceMail.IsPastDue(invoice);
            Color ink = pastDue ? InvoiceMail.PastDueInk : Theme.Ink;
            if (rowIndex % 2 == 1 && !pastDue)
                g.Fill(TableLeft + 0.5f, y, TableWidth - 1, RowH, Theme.GridAlt);
            g.Rect(TableLeft, y, TableWidth, RowH);
            g.Text(42, y + 12, Clip(DataFiles.GetRecord(invoice, "Invoice #").Trim(), 16), 8, pastDue, ink);
            g.Text(160, y + 12, InvoiceMail.FormatDate(invoice), 8, pastDue, ink);
            g.TextRight(
                420,
                y + 12,
                MoneyFormat.Display(DataFiles.InvoiceOutstanding(invoice)),
                8,
                pastDue,
                ink);
            g.Text(448, y + 12, pastDue ? "Past Due" : "Current", 8, pastDue, ink);
        }

        /// <summary>Total Outstanding under the invoice list.</summary>
        private static void DrawTotalRow(PdfDraw g, float y, decimal openTotal)
        {
            g.Fill(TableLeft, y, TableWidth, RowH, Theme.Navy);
            g.Text(42, y + 12, "TOTAL OUTSTANDING", 8, true, Theme.Cream);
            g.TextRight(420, y + 12, MoneyFormat.Display(openTotal), 8, true, Theme.Cream);
        }

        /// <summary>Remit note under the table.</summary>
        private static void DrawFooter(PdfDraw g)
        {
            g.Text(
                36,
                FooterY,
                "PLEASE REMIT THE TOTAL DUE. INTEREST MAY BE CHARGED AT 1.5% PER MONTH ON OVERDUE ACCOUNTS.",
                6.5f,
                false,
                Theme.Muted);
            g.Text(
                36,
                FooterY + 12,
                "IMPORTANT: NO CLAIMS OR REDUCTIONS ALLOWED UNLESS MADE IMMEDIATELY ON RECEIPT OF GOODS.",
                6.5f,
                false,
                Theme.Muted);
        }

        /// <summary>Trim to a column width so invoice numbers do not run into the date.</summary>
        private static string Clip(string text, int max)
        {
            text = (text ?? "").Trim();
            if (text.Length <= max)
                return text;
            return text[..max];
        }
    }
}
