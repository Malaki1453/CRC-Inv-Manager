namespace CastRightCatchInvManagement
{
    /// <summary>In-app Controls page. Opened from the ? button next to Settings.</summary>
    public partial class Help : Form, INavigationPage
    {
        private readonly Dictionary<string, Control> _sections = new(StringComparer.OrdinalIgnoreCase);
        private Panel _scroller = null!;

        /// <summary>Build the Controls page with jump chips and help sections.</summary>
        public Help()
        {
            InitializeComponent();
            BuildUi();
        }

        /// <summary>Controls is static text; nothing to refresh when the page is shown.</summary>
        public void HighlightCurrentPage() { }

        /// <summary>Lay out the section menu and help cards for each workspace topic.</summary>
        private void BuildUi()
        {
            UiStyle.ApplyChildPage(this);
            Padding = new Padding(28, 16, 16, 24);

            _scroller = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Theme.Cream,
                Padding = new Padding(0, 0, 12, 0)
            };

            var stack = new Panel
            {
                Location = new Point(0, 0),
                Width = 800,
                BackColor = Theme.Cream
            };

            var jump = new HorizontalSectionMenu(
                new[]
                {
                    ("General", "General"),
                    ("Windows", "Windows"),
                    ("Tables", "Tables"),
                    ("Purchases", "Purchases"),
                    ("Sales", "Sales"),
                    ("SalesOrder", "Sales orders"),
                    ("Invoices", "Invoices"),
                    ("Customers", "Customers"),
                    ("Lookups", "Other pages"),
                    ("Reports", "Reports"),
                    ("SignIn", "Sign in"),
                    ("Settings", "Settings"),
                    ("Admin", "Admin")
                },
                Jump);
            jump.Dock = DockStyle.Top;

            AddSection(stack, "General", "General",
                "Use the left sidebar to move between pages. Back and Forward arrows next to the page title go through pages you opened in this window. Gold means you can use that arrow; a faded arrow means there is nowhere to go. The side buttons on the mouse, Alt+Left, and Alt+Right do the same. The circular arrow next to them reloads the current page from the inventory server (or the local folder), same as F5. Those icons hide on Home with the header. Log out is at the bottom, next to your name.",
                "A loading window with a spinner shows while the app is opening data. If the main window is slow to appear, that spinner means it is still working.",
                "After sign-in you land on Home, a full-area image with no buttons. Click the logo in the top-left of the sidebar to return there.",
                DataLink.UseInventoryServer
                    ? "Connect to the inventory server before the rest of the workspace unlocks. Inventory data lives on that host, not in a folder on this PC."
                    : "Choose a data folder before the rest of the workspace unlocks.",
                "Green and red notices appear in the bottom-right. They close on their own or with ×.");

            AddSection(stack, "Windows", "Windows",
                "Middle-click a sidebar tab, or right-click and choose Open in another window, to open that page in another window. If that page is already open, that window comes to the front instead. Each page is still one shared form, so Sales and Create Invoice stay linked.",
                "Left-click a tab to show it in this window, or to switch to the window that already has it. Tabs open in another window have a muted gold mark. Extra windows list every open window at the top; right-click a tab to see that list too. Each window keeps its own Back and Forward history.",
                "If you close the original window while extras are open, a remaining window becomes the main one.",
                "PDFs open in a separate viewer window, not a sidebar tab. That window comes to the front when it opens; after that you can switch to other windows as usual.");

            AddSection(stack, "Tables", "Tables",
                "Every table page opens on a centered search field. Type to slide it to the top and show matching rows. Matching is not case-sensitive and can be any part of a cell, including a close spelling. On tables with dates, Dates next to the search bar opens From and To. Type MM/DD/YYYY, or shorter like 6/1/26 or 6.1.26; a period can stand in for a slash, including after a one-digit month or day. Two-digit years become MM/DD/YYYY when you leave the box. Only a real calendar date is kept. You can also click a date column header for a from/to filter on that column.",
                "Click a column heading (not the sort arrows) to open a filter box under that header. Type to hide rows that do not contain that text. Matching is not case-sensitive and can be any part of the cell, not the whole value.",
                "You can open and type in more than one column. A row stays visible only if it matches every filter that has text.",
                "Clear a filter box and click away to close it. Leave a value in the box to keep that filter on.",
                "Tables open sorted by the first column, A–Z, with that heading’s sort arrow highlighted. Click the arrows on a heading to sort that column A–Z or Z–A.",
                "Jump to column scrolls the table sideways to that heading without changing the filters.",
                "The circular arrow next to Back and Forward reloads the table from the inventory server (or the local folder) so you see rows other people just saved. F5 does the same. The spinner shows while it reads.",
                "Every row has Record Status: Live, waiting for confirmation to add, waiting for confirmation to edit, or waiting for confirmation to delete. Deleting a row always submits it for Review. Waiting add and edit rows stay in the table (tinted) until someone Accepts or Rejects them on Review. Waiting deletes stay visible on customers, vendors, inventory, and invoices; purchase and sales deletes stay hidden until an administrator reviews them. Reject on a delete puts the row back to Live. Purchases starts with PO #, record status, status, ship date, and order date. Sales starts with SO #, record status, status, ship date, and PO #. Invoices starts with Invoice #, SO #, PO #, record status, type, customer, vendor, ship date, due date, status, paid, and outstanding. Banking starts with date, record status, status, category, amount, account, description, and invoice #. Click the + header on the table to add columns. Right-click a column heading to hide it. Set default asks you to confirm, then saves the columns you have showing, and their order, as your default for that table. Default columns puts the table back to your saved default, or the original starting set if you have not saved one. Each signed-in user has their own defaults. The columns you show, hide, and rearrange are remembered the next time you open the app. The table stretches to fill the window. Dates in table cells show as MM/DD/YYYY.",
                "Double-click a row for View Details. On Purchases that popup shows vendor info from the vendor record, then the order header, then a table of every item on that PO. On Sales it shows customer info, then the order header, then every item on that sales order. Invoice on that page fills Create Invoice and closes details. On Customers and Vendors it opens identity and history. On Inventory it shows the item and lots. Edit purchase, Edit sales order, Edit invoice, Edit item, Edit customer, and Edit vendor on those details pages open the matching form. Other tables show every field on the row. Right-click for Edit Product or other row actions. That details popup is not a workspace window and cannot become the main window.");

            AddSection(stack, "Purchases", "Purchases",
                "Purchases lists current purchase rows, including unfinished ones from earlier terms. Completed purchases move into Old Inventory when you roll the term.",
                "New Purchase is one PO with as many product lines as you need, like Create Invoice. Type a vendor code or name to fill vendor and terms. Type an item code on a line to fill description and country of origin. Expiration is typed on that same line for the product. Cases fills volume from pack size × cases; you can then edit volume if the pounds received are different. Warehouse suggests vendors in the Warehouse lookup filter; you can still type a name that is not on that list. Freight Co, Freight Terms, and Freight / LB sit on the next-to-last header row; Warehouse is on the last named row, and Other sits under Warehouse. Other is what it is, the price, and whether that price is per pound or a flat rate. + adds another extra; − removes one. Per pound extras apply to every line; a flat extra is added once to the order total. Freight Terms is Collect or Delivered. + adds another product on the same PO. A line Total of a million or more shows as 1.23m, 1.78b, 2.00t, and so on; the footer Total stays in full dollars. Saving writes a purchase PDF. Right-click Show PDF on Purchases. Double-click a Purchases row to see vendor info, the order header, and every item on that PO.",
                "Saving a purchase writes a purchase PDF. Right-click Show PDF. Import Invoice PDF on Purchases or New Purchase reads a vendor invoice and fills New Purchase. Incoming vs outgoing is detected from the page. Incoming files stay here; invoices we issued open Create Invoice. Scans with no text still attach. Save writes the purchase PDF and keeps the original vendor file with the PO.",
                "Save writes one purchases row per line. Freight Co and the per-lb extras (overhead, freight, forwarder) apply to every line on that PO and are stored for tracking, not printed on invoices. Other extras are the list on that page: per pound on every line, or a flat amount on the order total. Freight Terms is Collect or Delivered and is stored on the PO.",
                "Purchase orders do not become invoices. A vendor invoice you receive is this purchase order.");

            AddSection(stack, "Sales", "Sales",
                "Sales lists sold product rows.",
                "New Sale opens Create Sales Order: one customer PO with as many product lines as you need, like New Purchase. Saving writes the sales rows and a sales-order PDF. Right-click Show PDF to redraw that same sales-order PDF and open it. SO # is written onto the sale when that order is saved.",
                "A new sales order is Open. Ready to Invoice on sales-order details sets Status to Ready to Invoice. Right-click Add to Invoice, or Shift+click a row, to add every line on that customer PO to Create Invoice after it is ready. If Create Invoice already has a different sale, it is cleared and replaced. Invoice on sales-order details does the same and closes the details window. Invoicing sets Status to Closed. After that, Edit sales order, Add to Invoice, and Invoice are greyed. Deleting the invoice (after Review Accept) sets Status back to Ready to Invoice and Edit works again. Edit the invoice from Invoices or Create Invoice.",
                "Shift+click a row to add those lines without leaving Sales.",
                "Middle-click a row to work with a sales order. If that sale already has an SO # and a PDF, the PDF opens. If not, Create Sales Order fills from that PO.");

            AddSection(stack, "SalesOrder", "Sales orders",
                "Create Sales Order is one customer PO with as many product lines as you need, like New Purchase. SO # is filled with the next number and can be typed on a new order; it is locked while editing, the same as Invoice #. Type a customer code or name to fill the header. Status starts as Open. Type an item code on a line to fill description and country of origin. Each product is its own line. Cases fills volume from pack size × cases; you can then edit volume if the pounds are different. Lot # is the purchase PO for that item and suggests POs that already have that item. If the pounds on a line are more than that lot has left, that line keeps the remaining weight and the leftover cases move to a new line so you can pick another lot. Customer PO is stored on the sale as Invoice #. Payment Term is the number of days from the customer’s Terms. Due Date is that many days after Ship Date and cannot be typed. Terms of 21 and a ship date of November 4 is due November 25. Both are stored on the sale and printed on the sales-order PDF. Warehouse suggests vendors in the Warehouse lookup filter; you can still type a name that is not on that list. Freight Co is a vendor list for tracking and is stored on the sale; it is not printed on the PDF. Freight / LB appears when Freight Co is filled. Other sits under Warehouse: what it is, the price, and whether that price is per pound or a flat rate. + adds another extra; − removes one. Per pound extras apply to every line amount; a flat extra is added once to the order total. Freight Terms is Collect or Delivered and is stored on the sale and printed on the sales-order PDF. Delivered requires a Freight Co that is already a vendor in the system; Collect does not. A line Amount of a million or more shows as 1.23m, 1.78b, 2.00t, and so on; the footer Total stays in full dollars. Double-click a Sales row to see customer info, the order header, and every item on that sales order. Ready to Invoice on that page sets Status to Ready to Invoice. Invoice then fills Create Invoice the same way as right-click Add to Invoice and closes the details window. Saving that invoice sets Status to Closed and greys Edit sales order, Invoice, and Add to Invoice until the invoice is deleted.",
                "Billing Address fills from the customer. Check Shipping is different from billing to show Ship To and pick a warehouse or type an address. Save shipping address on customer is optional and adds that Ship To as a warehouse when you save.",
                "Enter a customer PO, or middle-click a sale, to add every matching line.",
                "Save Sales Order writes the sales rows and a sales-order PDF, stores them in the database, writes the SO # onto those sales lines, and opens that PDF. Show PDF on Sales redraws that same sales-order PDF and opens it.");

            AddSection(stack, "Invoices", "Invoices",
                "Invoices lists invoices you issued to customers and invoices vendors issued to you (Type Issued or Received). Outstanding is how much is still owed (amount minus paid, or zero when the invoice is paid). Double-click View Details to see the invoice and the bank statements matched to it. Edit invoice opens Create Invoice. Shift-click selects a range of rows; Ctrl-click adds or removes one row. Bulk select keeps only invoices for that same customer or vendor. With more than one row selected, right-click shows only Review PDFs. That downloads those invoice PDFs on a background thread (the spinner shows downloading, renaming, then setting up the viewer). Accept attaches the files you already reviewed to Outlook, fills the subject as company / this company - Invoices n & n, leaves To blank, CCs ar@castrightcatch.com, and fills an HTML body with those invoices plus the open account (past-due rows and the past-due total in red). You can still edit before Send. Receive Payment is a gold button on each invoice row, and it is also on the details page and the right-click menu. It opens a window with banking statements on the left and lines matched to that invoice on the right. Statements whose Account or memo matches that customer’s (or vendor’s) bank account names sit at the top, then the closest amounts to the invoice. Match one or more deposits (customer invoices) or withdrawals (vendor invoices) to apply them. Only the amount still due is taken from a larger payment; leftover stays with that customer or vendor and can only be applied to their other invoices. Current balance on the customer drops by that leftover. Remaining is the invoice amount minus what was applied. The Receive Payment chip on the row is gold while money is still due and dull when the invoice is paid. Right-click Receive Payment still opens the matcher after it is paid so you can unmatch or rematch. Accepting a delete on Review takes that invoice off its bank lines; leftover stays with that customer or vendor as Unapplied. Right-click a matched statement on the invoice, on Banking, or on that customer’s Bank transactions tab and choose Unmatch payment if it was the wrong line. Matched statements also appear on that customer’s Bank transactions tab.",
                "On Create Invoice, type a sales order in SO / PO #. Suggestions show the number, customer, and item count. Picking one writes only the number. A sales order fills a customer invoice. If that SO # already has an invoice, the form switches to Edit Invoice, keeps that invoice number locked (it cannot be changed, the same as Invoice Total), and Save Invoice submits the change for review (same as editing an item code). Create Invoice still writes the new invoice immediately and lets you set the number. You can also right-click Add to Invoice or Shift+click sales, or type a customer PO on a line. Purchase orders do not become invoices; import a vendor invoice on Purchases. If another party is already on the draft, it is cleared and replaced. Locked lines cannot be edited. A line Amount of a million or more shows as 1.23m, 1.78b, 2.00t, and so on; Sub Total and Invoice Total stay in full dollars.",
                "On a customer invoice, Ship To is the customer address, Sold To is the name and contact, and the second strip is Sales Rep, Customer PO #, and SO #. The bottom left prints Wire Preferred from Admin remittance (bank, wire, ACH), Ref: Invoice plus the invoice number, and Remit from company email. There is no Note to customer block. On a received invoice, Sold To and Ship To are this company, the vendor is the issuer, and Contact is the vendor’s contact.",
                "Tax has a # / % button. # is a flat amount. % is a percent of the subtotal after discount. Freight Co next to Freight is a vendor you pick for tracking; it is stored on the invoice and is not printed on the PDF.",
                "Import Invoice PDF on Purchases, Invoices, or Create Invoice reads a vendor or customer invoice PDF. Incoming vs outgoing is detected from the page: if we are the sold-to / bill-to party it is a vendor invoice and fills New Purchase; if we are the issuer it fills Create Invoice. Product lines, CRC PO numbers (including from the file name), dates, terms, pack size, and origin are read from common seafood and freight layouts. A package-total row that splits into lots (50 cases into 22 and 28, with pounds on those rows) becomes those lot lines at the parent unit cost. If pounds × unit cost do not match the invoice total, a message asks you to double-check the work. Review before save. Scans with no text still attach. Create Invoice writes our letterhead PDF into the database in the same layout as sales-order PDFs. New Purchase writes a purchase-order PDF and keeps the original vendor file with the PO.",
                "PDFs live in the database and open in the app from there. Show PDF on an invoice opens that stored file; if it is missing, the invoice is redrawn and stored. Saving an invoice redraws and stores the PDF. An edit waiting in Review shows the new PDF; Reject puts the previous PDF back. Send opens the Outlook app you use day to day (not Outlook 2016) with that PDF attached; a spinner shows while Outlook is opening. For an invoice, subject and body fill the same way as Review PDFs (past-due rows in red), To stays blank, and Cc is ar@castrightcatch.com. You can still edit, then click Send there. Print stays on the viewer toolbar. Edit invoice, Edit sales order, Edit purchase, or Edit sale opens the matching form with that document loaded and closes this PDF window. Edit sales order is grey when that order is Closed. That window is not a workspace tab.");

            AddSection(stack, "Customers", "Customers",
                "The customer table shows company, DBA, phone, and current balance. Current balance is what that customer still owes us: remaining amounts on open invoices we issued, minus leftover deposits that have not been applied yet. A leftover payment shows as a lower (or negative) balance and as Unapplied on Bank transactions. It fills in while the table loads; you do not type it. Credit limit is the amount field on the customer. New Customer is a full page for adding a record. Billing address stays on the customer. Warehouses is a list of named ship-to addresses; add as many as that customer has. Banking includes routing number, account last 4, and a list of bank account names as they appear on statements. Receive Payment lists those matching names first, then the closest amounts. Double-click View Details for Identity (including contact, terms, credit limit, billing, and warehouses), a Banking section (routing number, account last 4, and bank account names), and tabs for Description, Sales, Invoices, and Bank transactions. Invoices on that page is that customer’s invoices only: same filters, + columns, Receive Payment, and Review PDFs as the Invoices table. It starts with Invoice #, SO #, PO #, type, ship date, due date, amount, and outstanding. Record status stays off that card (waiting rows are still gold). Bank transactions lists statement lines tagged to that customer, including payments matched with Receive Payment. Double-click a line that has an Invoice # to open that invoice and see every statement linked to it. Right-click a matched line and choose Unmatch payment to take it off that invoice. Right-click Create statement opens a letterhead PDF of that customer’s open invoices, with past-due rows in red, the same open-account list as the invoice email. Edit customer on that page, or right-click Edit Customer, opens the catalog form. Hide Routing Number and Account Number on a group if those users should not see bank details.",
                "Warehouses fill Ship To on sales orders through the same suggest list as customer and item codes. Invoices use the first warehouse, or billing when none are on file.");

            AddSection(stack, "Lookups", "Vendors, inventory, and other lists",
                "The vendor table shows company, DBA, phone, and current balance. Current balance is what we still owe that vendor: purchase lot totals minus payments on banking statements. Type is required. Import list loads a vendor CSV (same headings as the table). Codes already in the database are skipped. New Vendor Banking includes routing number, account last 4, and a list of bank account names as they appear on statements. Receive Payment lists those matching names first, then the closest amounts. Double-click View Details for Identity, Banking (routing, last 4, and account names), and tabs for Description, Purchases, Invoices, and Bank transactions. Invoices on that page is that vendor’s invoices only: same filters, + columns, Receive Payment, and Review PDFs as the Invoices table. It starts with Invoice #, SO #, PO #, type, ship date, due date, amount, and outstanding. Record status stays off that card (waiting rows are still gold). Edit vendor on that page, or right-click Edit Vendor, opens the catalog form. Administrators manage types and lookup filters under Admin management: a filter is a set of types (Logistics can include Trucking) and can be used by more than one field. New Purchase Forwarder, Logistics, Freight Co, and Location, and New Sale Freight Co and Warehouse, each pick a filter. Check types into the Warehouse filter so those fields suggest vendors. Hide Routing Number and Account Number on a group if those users should not see bank details.",
                "Vendors and Inventory are lookup tables used on purchase and sales forms. New Item adds a catalog row including pack size and product condition (Fresh, Frozen, or PF — previously frozen). Double-click an inventory row for lots; Edit item on that page opens the catalog form. Administrators can add more condition names under Admin management. Expiration date is entered on each New Purchase line, not on the item. Picking an item on New Purchase or New Sale fills pack size from that catalog entry.",
                "Debits and Credits are process tables: unfinished rows stay live, and completed rows move into Old Inventory when you roll the term.",
                "Banking shows imported and live-feed transactions. Status is Unmatched until money is applied, Partially matched when some leftover remains, and Matched when every penny is on invoices. Category is Not categorized until you pick one of the names from Admin management. Uncategorized lines are yellow and stay at the top of the table as long as they match the filters. Right-click Set category, or change Category on View Details. The live Plaid login is one company bank: every signed-in user sees the same feed. Only an administrator can connect, reconnect, or disconnect it. Accounts labels the bank accounts used when reading a statement file. Read file imports OFX, QFX, or CSV and skips duplicates. Connect bank opens the bank login on this PC; the inventory server holds the Plaid secret, stores the access token, and imports transactions. Sync live feed pulls new lines without opening the bank login again. Right-click a line that is matched to an invoice and choose Unmatch payment if it was applied to the wrong invoice.");

            AddSection(stack, "Reports", "Reports",
                "Reports use the current database view. Switch to Old to include archived process rows with live ones. Rows still waiting for confirmation to add are left out of report totals.",
                "Aging has Customers and Vendors tabs. Each tab groups open invoices under the customer or vendor they belong to. Click a name to expand the invoices. Receive Payment on an expanded invoice row matches bank statements the same way as the Invoices table. Right-click a customer or vendor to create a statement PDF of the invoices still due. Filter the open table if you want. Customer risk is credit limit, open invoices, and overdue amounts.",
                "Monthly P&L and profit per species compare sale amounts to lot cost (purchase cost / lb × pounds sold). Profit per species lists species totals; click a species to expand item codes. Supplier performance is purchase volume and cost by vendor.",
                "Commission tracker lists deals by PO / SO. There is no commission percentage in Settings yet, so it shows sale volume only.",
                "Export CSV downloads the open report as a spreadsheet file. The file starts with the report name, scope, and the summary totals from the top of the page, then the table. Aging statement PDFs come from a right-click on a customer or vendor; CSV is still there so you can sort and filter the full report in Excel.");

            AddSection(stack, "SignIn", "Sign in",
                DataLink.UseInventoryServer
                    ? "The app asks you to sign in after you connect to the inventory server, unless you checked Stay signed in on this PC."
                    : "The app asks you to sign in after you choose a data folder, unless you checked Stay signed in on this PC.",
                DataLink.UseInventoryServer
                    ? "The first IT user is created on the server PC (CrcInventoryServer --bootstrap). Clients cannot create it."
                    : "If there is no IT user yet, the sign-in screen lets you create one. That person is always IT.",
                "IT users and administrators see Admin in the sidebar. User management is a tab on that page.",
                "When IT adds a user, a random password is created (at least 8 characters, with a capital letter, a number, and a symbol). If SMTP is set, a spinner shows while the login email is sending. A Copy text button is always there so you can paste the username and password into a message yourself. That person must choose a new password on first sign-in. Forgot password tells them to call IT support. Sign-in locks for 15 minutes after every five wrong passwords. Thirty wrong sign-ins flags the account as Locked on User management. IT calls the person (or they call IT), then Clear lock to keep their password, or Set password to give them a new one over the phone.",
                "Stay signed in is one Admin setting for everyone (On or Off, how many days, and idle hours). When it is On, the sign-in screen has a checkbox to remember this PC. Log out at the bottom of the sidebar (or Sign out in Settings) ends it on this PC.");

            AddSection(stack, "Settings", "Settings",
                "Your account: username, name, email, password, and Sign out. Log out is also at the bottom of the sidebar. Any signed-in user can change their own account. Call IT support to reset a forgotten password.",
                DataLink.UseInventoryServer
                    ? "Data lives on the inventory server this company hosts (SQLite files on that PC). Clients never open the database files; they send and receive data on an encrypted stream. The desktop app connects to inventory.castrightcatch.com. On the Linux host, sudo serverClear wipes inventory data, stored PDFs, bank links, and users after a password and two yes confirmations. Company settings and login email stay. Then create the first IT user with --bootstrap and start the service again."
                    : "Point every computer at the same shared data folder so they share the database and these settings. Choose the folder on the sign-in screen. crc_inventory.db lives there.",
                "The Current / Old toggle is on the sidebar, not in Settings. Current is live work. Old shows archived rows plus current work. Customers, vendors, inventory, accounts, and settings stay in the live database.",
                "Login email (SMTP) is on Admin → Admin management, not in Settings. One administrator sets the sending mailbox once; it is used for every new user. Gmail is smtp.gmail.com, port 587, with a Gmail app password. Microsoft 365 is smtp.office365.com. A blank host follows the login email. If the email still does not send, use Copy text on the user-saved dialog.",
                "The ? button next to Settings opens this Controls page.");

            AddSection(stack, "Admin", "Admin",
                "IT and administrators see Admin in the sidebar. It has User management, Groups, and Admin management. The Admin management tab is only for administrators.",
                "User management: add and edit users, assign one or more groups, reset passwords, assign IT or administrator, and (administrators only) Data access from the right-click menu. Groups includes built-in Admin and IT. Admin cannot be changed or deleted: Settings and User management, no inventory tables. Only an administrator can change IT permissions. Other groups can be edited by IT and administrators. A user can be in several groups; anything those groups allow wins over what they block. A setting you turn on or off for that user overrides the groups. Reset to groups on Data access clears those overrides.",
                "Pages is a tab on Admin: the tree is the sidebar. Drag a page onto another page to nest it in a new dropdown. Drag onto a folder to put it inside. Drag to the top or bottom of a row to reorder. Add tab creates an empty dropdown. Rename a folder or a page to change the sidebar name; window titles follow the page name. Uncheck a folder to hide everything in it.",
                "Review in the sidebar lists queued adds, edits, and deletes. Invoice edits always go here; creating an invoice does not. Every delete goes here. Confirm-first users still write the row into the table with Record Status set to waiting for confirmation. Double-click a request to see every field; a changed field shows the old value → new value. Accept and Reject are on that window. Accept marks it Live (or deletes it if the request was a delete). Reject undoes the waiting add, restores the previous values on an edit, or puts a waiting delete back to Live so the row shows in the table again. Shift-click and right-click to accept or reject more than one. People with automatic write access on a visible table can open Review.",
                "Admin management: Company information (business name, address, phone, email, payment terms), invoice remittance (bank name, wire routing and account, ACH routing and account, printed as Wire Preferred on customer invoices; Remit uses company email), stay signed in (on/off toggle, days, idle hours), document numbers (sales order and product / purchase PO patterns, start, and reuse missing numbers), vendor types and lookup filters, product conditions for New Item, bank categories for Banking (Not categorized is built in), login email (SMTP) for new-user messages, and the live bank feed. Company information and document numbers are stored on the inventory server so every computer uses the same values and prints the same details on PDFs. Click Save after you change the login email or password so it is stored for every user. Show on the password box only previews a password you just typed; the saved password stays hidden. Only administrators can open this tab or change those settings.",
                "People with Banking can still see imported transactions and read a bank file. They cannot sync the live feed, log into the bank, or disconnect the company Plaid login.",
                "API keys are a one-time setup under Admin management > API keys, or Banking > Connect bank when keys are still empty. Create an account at dashboard.plaid.com, copy Client ID and Secret from Team Settings > Keys, save them (sandbox while testing), then Connect bank. The secret is stored on the inventory server and is not sent back to this PC. Sandbox test login is user_good / pass_good. After Plaid approves Production, switch the environment to production to connect a real bank.");

            LayoutStack(stack);
            stack.Resize += (_, _) => LayoutStack(stack);
            _scroller.Resize += (_, _) =>
            {
                int width = Math.Max(520, _scroller.ClientSize.Width - 8);
                stack.Width = width;
                LayoutStack(stack);
            };
            _scroller.Controls.Add(stack);

            Controls.Add(_scroller);
            Controls.Add(jump);
        }

        /// <summary>One Controls heading plus body paragraphs, registered for the jump chips.</summary>
        private void AddSection(Control host, string key, string title, params string[] lines)
        {
            var card = new CardPanel
            {
                Padding = new Padding(20, 16, 20, 16),
                Margin = new Padding(0)
            };

            var heading = new Label
            {
                Text = title,
                Font = Theme.SectionTitle,
                ForeColor = Theme.Navy,
                AutoSize = true,
                Location = new Point(20, 14)
            };

            var body = new Label
            {
                Text = string.Join(Environment.NewLine + Environment.NewLine, lines),
                Font = Theme.Body,
                ForeColor = Theme.Ink,
                AutoSize = false,
                Location = new Point(20, 48)
            };

            card.Controls.Add(heading);
            card.Controls.Add(body);
            card.Tag = body;
            host.Controls.Add(card);
            _sections[key] = card;
        }

        /// <summary>Stack cards vertically and size each body to the wrapped text height.</summary>
        private static void LayoutStack(Panel stack)
        {
            int y = 0;
            int width = Math.Max(480, stack.Width);
            foreach (Control card in stack.Controls)
            {
                card.Left = 0;
                card.Top = y;
                card.Width = width;
                // Each card stores its body label so height can follow wrapped text.
                if (card.Tag is Label body)
                {
                    body.MaximumSize = new Size(Math.Max(200, width - 48), 0);
                    body.Width = Math.Max(200, width - 48);
                    body.Height = Math.Max(40, TextRenderer.MeasureText(
                        body.Text,
                        body.Font,
                        new Size(body.Width, int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height + 8);
                    card.Height = body.Top + body.Height + 20;
                }

                y += card.Height + 12;
            }

            stack.Height = y + 8;
        }

        /// <summary>Scroll the Controls page so the named section is at the top.</summary>
        private void Jump(string key)
        {
            // Unknown chip keys are ignored so a renamed section cannot crash jump.
            if (!_sections.TryGetValue(key, out var section))
                return;

            _scroller.ScrollControlIntoView(section);
            section.Focus();
        }
    }

    /// <summary>Jump chips across the top of Controls.</summary>
    internal sealed class HorizontalSectionMenu : Panel
    {
        private readonly Button _toggle;
        private readonly Panel _strip;
        private readonly FlowLayoutPanel _chips;
        private readonly Button _left;
        private readonly Button _right;
        private bool _expanded;
        private int _offset;

        /// <summary>Build the Controls heading, expand toggle, and scrollable section chips.</summary>
        public HorizontalSectionMenu((string Key, string Text)[] items, Action<string> jump)
        {
            Height = 64;
            BackColor = Theme.Cream;
            Padding = new Padding(0, 8, 20, 10);

            var heading = new Label
            {
                Text = "Controls",
                Font = Theme.SectionTitle,
                ForeColor = Theme.Navy,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Dock = DockStyle.Left,
                Width = 118
            };

            _toggle = new Button
            {
                Text = "Sections   ›",
                Dock = DockStyle.Left,
                Width = 136,
                TabStop = false
            };
            Theme.StyleOutlineButton(_toggle);
            _toggle.Margin = new Padding(0, 4, 12, 4);
            _toggle.Click += (_, _) => SetExpanded(!_expanded);

            _left = MakeArrow("‹");
            _left.Dock = DockStyle.Left;
            _left.Click += (_, _) => ScrollBy(-180);

            _right = MakeArrow("›");
            _right.Dock = DockStyle.Right;
            _right.Click += (_, _) => ScrollBy(180);

            _strip = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Cream,
                AutoScroll = false,
                Visible = false,
                Padding = new Padding(12, 0, 12, 0)
            };
            Theme.EnableDoubleBuffer(_strip);

            _chips = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                BackColor = Theme.Cream,
                Padding = new Padding(4, 4, 16, 4),
                Location = new Point(12, 0)
            };

            foreach (var item in items)
            {
                var btn = new Button
                {
                    Text = item.Text,
                    AutoSize = true,
                    Height = 32,
                    Margin = new Padding(0, 2, 12, 2),
                    Padding = new Padding(12, 0, 12, 0),
                    TabStop = false,
                    Tag = item.Key
                };
                Theme.StyleOutlineButton(btn);
                btn.Click += (_, _) => jump((string)btn.Tag!);
                _chips.Controls.Add(btn);
            }

            _strip.Controls.Add(_chips);
            _strip.MouseWheel += StripWheel;
            _chips.MouseWheel += StripWheel;
            foreach (Control child in _chips.Controls)
                child.MouseWheel += StripWheel;

            _strip.Resize += (_, _) =>
            {
                CenterChips();
                ClampOffset();
                UpdateArrows();
            };
            _chips.SizeChanged += (_, _) =>
            {
                CenterChips();
                ClampOffset();
                UpdateArrows();
            };

            Controls.Add(_strip);
            Controls.Add(_right);
            Controls.Add(_left);
            Controls.Add(_toggle);
            Controls.Add(heading);

            _left.Visible = false;
            _right.Visible = false;
        }

        /// <summary>Show or hide the chip strip; collapse also resets horizontal scroll.</summary>
        private void SetExpanded(bool expanded)
        {
            _expanded = expanded;
            _toggle.Text = _expanded ? "Sections   ‹" : "Sections   ›";
            _strip.Visible = _expanded;
            // Start at the first chip when they collapse and reopen.
            if (!_expanded)
                _offset = 0;
            CenterChips();
            ClampOffset();
            UpdateArrows();
        }

        /// <summary>Shift chips left or right, then clamp to the strip width.</summary>
        private void ScrollBy(int delta)
        {
            _offset += delta;
            ClampOffset();
            UpdateArrows();
        }

        /// <summary>Keep chip scroll within the overflow range so arrows do not overshoot.</summary>
        private void ClampOffset()
        {
            int view = Math.Max(0, _strip.ClientSize.Width - _strip.Padding.Horizontal);
            int max = Math.Max(0, _chips.Width - view);
            _offset = Math.Max(0, Math.Min(max, _offset));
            _chips.Left = _strip.Padding.Left - _offset;
        }

        /// <summary>Vertically center chips in the strip.</summary>
        private void CenterChips()
        {
            int y = Math.Max(0, (_strip.ClientSize.Height - _chips.Height) / 2);
            _chips.Top = y;
        }

        /// <summary>Horizontal-scroll chips with the mouse wheel while the strip is open.</summary>
        private void StripWheel(object? sender, MouseEventArgs e)
        {
            // Wheel should not steal scroll from the help body when chips are hidden.
            if (!_expanded)
                return;
            ScrollBy(-Math.Sign(e.Delta) * 80);
            // Stop the parent scroller from moving when the chip strip handled the wheel.
            if (e is HandledMouseEventArgs handled)
                handled.Handled = true;
        }

        /// <summary>Show overflow arrows only when expanded chips do not fit.</summary>
        private void UpdateArrows()
        {
            int view = Math.Max(0, _strip.ClientSize.Width - _strip.Padding.Horizontal);
            bool overflow = _expanded && _chips.Width > view + 2;
            _left.Visible = overflow;
            _right.Visible = overflow;
        }

        /// <summary>Borderless chip-strip arrow used for left/right overflow.</summary>
        private static Button MakeArrow(string text)
        {
            var btn = new Button
            {
                Text = text,
                Width = 36,
                TabStop = false,
                Visible = false
            };
            Theme.StyleOutlineButton(btn);
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }
    }
}
