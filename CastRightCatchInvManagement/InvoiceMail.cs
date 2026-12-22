using System.Net;
using System.Text;

namespace CastRightCatchInvManagement
{
    /// <summary>Subject and body for a customer (or vendor) invoice email, matching the Gold Star layout.</summary>
    internal static class InvoiceMail
    {
        internal const string PastDueColor = "#C82613";
        internal static readonly Color PastDueInk = Color.FromArgb(0xC8, 0x26, 0x13);

        internal readonly record struct Draft(string Subject, string Html, string Plain);

        /// <summary>Build subject and body from the attached invoices and that company’s other open invoices.</summary>
        public static Draft Build(IReadOnlyList<Dictionary<string, string>> attached)
        {
            var invoices = attached
                .Where(row => DataFiles.GetRecord(row, "Invoice #").Trim().Length > 0)
                .ToList();
            if (invoices.Count == 0)
                return new Draft("", "", "");

            string company = CompanyName(invoices[0]);
            string crc = CrcName();
            var numbers = invoices
                .Select(row => DataFiles.GetRecord(row, "Invoice #").Trim())
                .ToList();
            string subject = SubjectLine(company, crc, numbers);
            var open = OpenInvoicesForCompany(invoices[0]);
            string html = HtmlBody(invoices, numbers, open);
            string plain = PlainBody(invoices, numbers, open);
            return new Draft(subject, html, plain);
        }

        private static string CompanyName(Dictionary<string, string> invoice)
        {
            if (DataFiles.IsReceivedInvoice(invoice))
                return DataFiles.GetRecordAny(invoice, "Vendor", "Vendor Name").Trim();
            return DataFiles.GetRecordAny(invoice, "Customer", "Customer Name").Trim();
        }

        private static string CrcName()
        {
            string name = (AppState.BusinessName ?? "").Trim();
            return name.Length > 0 ? name : "Cast Right Catch";
        }

        private static string SubjectLine(string company, string crc, List<string> numbers)
        {
            string invoices = InvoiceList(numbers, hash: false, subject: true);
            if (company.Length == 0)
                return crc + " - " + invoices;
            return company + " / " + crc + " - " + invoices;
        }

        private static string InvoiceList(List<string> numbers, bool hash, bool subject)
        {
            string Mark(string number) => hash ? "#" + number : number;
            if (numbers.Count == 1)
                return "Invoice " + Mark(numbers[0]);
            if (numbers.Count == 2)
                return "Invoices " + Mark(numbers[0]) + (subject ? " & " : " and ") + Mark(numbers[1]);
            var parts = new StringBuilder("Invoices ");
            for (int i = 0; i < numbers.Count; i++)
            {
                if (i > 0 && i == numbers.Count - 1)
                    parts.Append(subject ? " & " : ", and ");
                else if (i > 0)
                    parts.Append(", ");
                parts.Append(Mark(numbers[i]));
            }

            return parts.ToString();
        }

        /// <summary>Open issued invoices for this customer, oldest due date first.</summary>
        internal static List<Dictionary<string, string>> OpenInvoicesForCustomer(
            Dictionary<string, string> customer) =>
            OpenInvoicesWhere(row => DataFiles.InvoiceMatchesCustomer(row, customer));

        private static List<Dictionary<string, string>> OpenInvoicesForCompany(
            Dictionary<string, string> sample) =>
            OpenInvoicesWhere(row => DataFiles.InvoiceSameCompany(sample, row));

        private static List<Dictionary<string, string>> OpenInvoicesWhere(
            Func<Dictionary<string, string>, bool> match)
        {
            var list = new List<Dictionary<string, string>>();
            foreach (var row in DataFiles.ReadRecords(DataFiles.Invoices))
            {
                if (DataFiles.IsWaitingAdd(row) || DataFiles.InvoiceIsClosed(row))
                    continue;
                if (!match(row))
                    continue;
                list.Add(row);
            }

            list.Sort((a, b) =>
            {
                var da = DueDate(a);
                var db = DueDate(b);
                int byDate = Nullable.Compare(da, db);
                if (byDate != 0)
                    return byDate;
                return string.Compare(
                    DataFiles.GetRecord(a, "Invoice #"),
                    DataFiles.GetRecord(b, "Invoice #"),
                    StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static string Greeting()
        {
            int hour = DateTime.Now.Hour;
            if (hour < 12)
                return "Good morning,";
            if (hour < 17)
                return "Good afternoon,";
            return "Good evening,";
        }

        private static string HtmlBody(
            List<Dictionary<string, string>> attached,
            List<string> numbers,
            List<Dictionary<string, string>> open)
        {
            decimal newTotal = attached.Sum(row => DataFiles.ParseMoney(DataFiles.GetRecord(row, "Amount")));
            decimal openTotal = 0m;
            decimal pastDueTotal = 0m;
            foreach (var row in open)
            {
                decimal due = DataFiles.InvoiceOutstanding(row);
                openTotal += due;
                if (IsPastDue(row))
                    pastDueTotal += due;
            }

            var html = new StringBuilder();
            html.Append("<html><body style=\"font-family:Calibri,Arial,sans-serif;font-size:12pt;color:#000;\">");
            html.Append("<p>").Append(Esc(Greeting())).Append("</p>");
            html.Append("<p>Please find attached ").Append(Esc(InvoiceList(numbers, hash: true, subject: false)));
            html.Append(", along with the supporting shipping documentation.</p>");
            foreach (var row in attached)
            {
                html.Append("<p><b>Invoice #").Append(Esc(DataFiles.GetRecord(row, "Invoice #").Trim())).Append("</b></p>");
                html.Append("<ul>");
                html.Append("<li>Customer PO: ").Append(Esc(DataFiles.GetRecord(row, "PO #").Trim())).Append("</li>");
                html.Append("<li>SO #: ").Append(Esc(DataFiles.GetRecord(row, "SO #").Trim())).Append("</li>");
                html.Append("<li>Invoice Amount: ").Append(Esc(MoneyFormat.Display(DataFiles.ParseMoney(DataFiles.GetRecord(row, "Amount"))))).Append("</li>");
                html.Append("<li>Due Date: ").Append(Esc(FormatDate(row))).Append("</li>");
                html.Append("</ul>");
            }

            html.Append("<p><b>Total New Invoices: ").Append(Esc(MoneyFormat.Display(newTotal))).Append("</b></p>");
            html.Append("<hr>");
            html.Append("<p><b>Current Open Account Balance: ").Append(Esc(MoneyFormat.Display(openTotal))).Append("</b><br>");
            html.Append("<b>Total Past-Due Balance: ");
            if (pastDueTotal > 0)
                html.Append("<span style=\"color:").Append(PastDueColor).Append(";\">")
                    .Append(Esc(MoneyFormat.Display(pastDueTotal)))
                    .Append("</span>");
            else
                html.Append(Esc(MoneyFormat.Display(pastDueTotal)));
            html.Append("</b></p>");
            html.Append("<table style=\"border-collapse:collapse;border-spacing:0;\">");
            html.Append("<tr>");
            html.Append(Th("Invoice #")).Append(Th("Due Date")).Append(Th("Open Balance")).Append(Th("Status"));
            html.Append("</tr>");
            foreach (var row in open)
            {
                bool pastDue = IsPastDue(row);
                string style = pastDue
                    ? "color:" + PastDueColor + ";font-weight:bold;"
                    : "color:#000;";
                html.Append("<tr>");
                html.Append(Td(DataFiles.GetRecord(row, "Invoice #").Trim(), style, pastDue));
                html.Append(Td(FormatDate(row), style, pastDue));
                html.Append(Td(MoneyFormat.Display(DataFiles.InvoiceOutstanding(row)), style, pastDue));
                html.Append(Td(pastDue ? "Past Due" : "Current", style, pastDue));
                html.Append("</tr>");
            }

            html.Append("<tr>");
            html.Append(Td("Total Outstanding", "font-weight:bold;", true));
            html.Append(Td("", "", false));
            html.Append(Td(MoneyFormat.Display(openTotal), "font-weight:bold;", true));
            html.Append(Td("", "", false));
            html.Append("</tr></table>");
            html.Append("<p>Please provide a payment status update and anticipated payment dates for the past-due invoices. If any payments have already been issued, please provide the corresponding remittance details.</p>");
            html.Append("<p>Thank you!</p>");
            html.Append("</body></html>");
            return html.ToString();
        }

        private static string PlainBody(
            List<Dictionary<string, string>> attached,
            List<string> numbers,
            List<Dictionary<string, string>> open)
        {
            decimal newTotal = attached.Sum(row => DataFiles.ParseMoney(DataFiles.GetRecord(row, "Amount")));
            decimal openTotal = 0m;
            decimal pastDueTotal = 0m;
            foreach (var row in open)
            {
                decimal due = DataFiles.InvoiceOutstanding(row);
                openTotal += due;
                if (IsPastDue(row))
                    pastDueTotal += due;
            }

            var text = new StringBuilder();
            text.AppendLine(Greeting());
            text.AppendLine();
            text.Append("Please find attached ").Append(InvoiceList(numbers, hash: true, subject: false));
            text.AppendLine(", along with the supporting shipping documentation.");
            text.AppendLine();
            foreach (var row in attached)
            {
                text.Append("Invoice #").AppendLine(DataFiles.GetRecord(row, "Invoice #").Trim());
                text.Append("  * Customer PO: ").AppendLine(DataFiles.GetRecord(row, "PO #").Trim());
                text.Append("  * SO #: ").AppendLine(DataFiles.GetRecord(row, "SO #").Trim());
                text.Append("  * Invoice Amount: ").AppendLine(MoneyFormat.Display(DataFiles.ParseMoney(DataFiles.GetRecord(row, "Amount"))));
                text.Append("  * Due Date: ").AppendLine(FormatDate(row));
                text.AppendLine();
            }

            text.Append("Total New Invoices: ").AppendLine(MoneyFormat.Display(newTotal));
            text.AppendLine();
            text.Append("Current Open Account Balance: ").AppendLine(MoneyFormat.Display(openTotal));
            text.Append("Total Past-Due Balance: ").AppendLine(MoneyFormat.Display(pastDueTotal));
            text.AppendLine();
            text.AppendLine("Invoice #\tDue Date\tOpen Balance\tStatus");
            foreach (var row in open)
            {
                text.Append(DataFiles.GetRecord(row, "Invoice #").Trim()).Append('\t');
                text.Append(FormatDate(row)).Append('\t');
                text.Append(MoneyFormat.Display(DataFiles.InvoiceOutstanding(row))).Append('\t');
                text.AppendLine(IsPastDue(row) ? "Past Due" : "Current");
            }

            text.Append("Total Outstanding\t\t").AppendLine(MoneyFormat.Display(openTotal));
            text.AppendLine();
            text.AppendLine("Please provide a payment status update and anticipated payment dates for the past-due invoices. If any payments have already been issued, please provide the corresponding remittance details.");
            text.AppendLine("Thank you!");
            text.AppendLine("Best Regards,");
            return text.ToString();
        }

        internal static bool IsPastDue(Dictionary<string, string> invoice)
        {
            if (DataFiles.InvoiceOutstanding(invoice) <= 0)
                return false;
            var due = DueDate(invoice);
            return due != null && due.Value.Date < DateTime.Today;
        }

        private static DateTime? DueDate(Dictionary<string, string> invoice)
        {
            string text = DataFiles.GetRecord(invoice, "Due Date").Trim();
            if (text.Length == 0)
                return null;
            return DateTime.TryParse(text, out var date) ? date : null;
        }

        internal static string FormatDate(Dictionary<string, string> invoice)
        {
            var due = DueDate(invoice);
            if (due == null)
                return DataFiles.GetRecord(invoice, "Due Date").Trim();
            return due.Value.ToString("MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string Th(string text) =>
            "<th style=\"text-align:left;padding:2px 16px 2px 0;font-weight:bold;\">" + Esc(text) + "</th>";

        private static string Td(string text, string style, bool bold)
        {
            string inner = Esc(text);
            if (bold)
                inner = "<b>" + inner + "</b>";
            return "<td style=\"padding:2px 16px 2px 0;" + style + "\">" + inner + "</td>";
        }

        private static string Esc(string text) => WebUtility.HtmlEncode(text ?? "");
    }
}
