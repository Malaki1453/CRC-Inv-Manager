using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CastRightCatchInvManagement
{
    /// <summary>Opens a new Outlook message with a file attached so the user can finish sending it.</summary>
    internal static class OutlookMail
    {
        private static readonly object LiveGate = new();
        private static readonly List<LiveMail> Live = new();
        private static readonly List<System.Windows.Forms.Timer> SentWatchers = new();
        private static SynchronizationContext? UiContext;

        /// <summary>Open a blank Outlook compose window with <paramref name="pdfPath"/> attached as <paramref name="displayName"/>.</summary>
        public static bool TryCompose(
            string pdfPath,
            string? displayName,
            string? kind,
            string? key,
            out string error)
        {
            return TryCompose(new[] { (pdfPath, displayName) }, kind, key, out error);
        }

        /// <summary>Open Outlook with every listed PDF attached so the user can finish and Send.</summary>
        public static bool TryCompose(
            IReadOnlyList<(string Path, string? DisplayName)> files,
            string? kind,
            string? key,
            out string error)
        {
            error = "";
            UiContext ??= SynchronizationContext.Current;
            var attachments = new List<(string Path, string FileName)>();
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                if (string.IsNullOrWhiteSpace(file.Path) || !File.Exists(file.Path))
                    continue;
                string fileName = UniqueAttachmentName(usedNames, AttachmentFileName(file.Path, file.DisplayName));
                string attach = CopyForSend(file.Path, fileName) ?? file.Path;
                attachments.Add((attach, fileName));
            }

            if (attachments.Count == 0)
            {
                error = files.Count > 1
                    ? "The PDFs could not be found."
                    : "The PDF could not be found.";
                return false;
            }

            string subject = ComposeSubject(attachments);
            return TryNewOutlook(attachments, subject, "", "", "", out error);
        }

        /// <summary>Open Outlook with the PDFs attached and a prepared subject and body. To stays blank.</summary>
        public static bool TryCompose(
            IReadOnlyList<(string Path, string? DisplayName)> files,
            string subject,
            string htmlBody,
            string plainBody,
            out string error)
        {
            error = "";
            UiContext ??= SynchronizationContext.Current;
            var attachments = new List<(string Path, string FileName)>();
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                if (string.IsNullOrWhiteSpace(file.Path) || !File.Exists(file.Path))
                    continue;
                string fileName = UniqueAttachmentName(usedNames, AttachmentFileName(file.Path, file.DisplayName));
                string attach = CopyForSend(file.Path, fileName) ?? file.Path;
                attachments.Add((attach, fileName));
            }

            if (attachments.Count == 0)
            {
                error = files.Count > 1
                    ? "The PDFs could not be found."
                    : "The PDF could not be found.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(subject))
                subject = ComposeSubject(attachments);
            return TryNewOutlook(
                attachments,
                subject,
                htmlBody,
                plainBody,
                PdfLetterhead.InvoiceEmail,
                out error);
        }

        /// <summary>Document title as a .pdf file name, without the viewer’s temp hex prefix.</summary>
        private static string AttachmentFileName(string pdfPath, string? displayName)
        {
            string name = SanitizeFileName(displayName);
            if (name.Length == 0)
                name = SanitizeFileName(Path.GetFileNameWithoutExtension(pdfPath));
            if (name.Length == 0)
                name = "document";
            if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                name += ".pdf";
            return name;
        }

        /// <summary>Replace characters Windows will not allow in a file name.</summary>
        private static string SanitizeFileName(string? name)
        {
            string text = (name ?? "").Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
                text = text.Replace(c, '-');
            return text.Trim(' ', '.');
        }

        /// <summary>Keep attachment file names unique inside one email.</summary>
        private static string UniqueAttachmentName(HashSet<string> used, string fileName)
        {
            string unique = fileName;
            int n = 2;
            while (!used.Add(unique))
            {
                unique = Path.GetFileNameWithoutExtension(fileName) + "-" + n + ".pdf";
                n++;
            }

            return unique;
        }

        /// <summary>Subject from the attached file names, shortened when the list is long.</summary>
        private static string ComposeSubject(List<(string Path, string FileName)> attachments)
        {
            var stems = new List<string>();
            foreach (var item in attachments)
                stems.Add(Path.GetFileNameWithoutExtension(item.FileName));
            if (stems.Count == 1)
                return stems[0];
            string listed = string.Join(", ", stems);
            return listed.Length <= 80 ? listed : stems.Count + " invoices";
        }

        /// <summary>Copy into a send folder under the document name so Outlook is not sharing the WebView2 temp file.</summary>
        private static string? CopyForSend(string pdfPath, string fileName)
        {
            try
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CastRightCatchInvManagement",
                    "PdfSend");
                Directory.CreateDirectory(folder);
                SweepOldCopies(folder);

                string dest = Path.Combine(folder, fileName);
                if (!string.Equals(
                    Path.GetFullPath(pdfPath),
                    Path.GetFullPath(dest),
                    StringComparison.OrdinalIgnoreCase))
                    File.Copy(pdfPath, dest, overwrite: true);
                return dest;
            }
            catch
            {
                Warn("Failed to copy the PDF.");
                return null;
            }
        }

        /// <summary>Drop send copies older than a day so the folder does not grow without bound.</summary>
        private static void SweepOldCopies(string folder)
        {
            DateTime cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (string path in Directory.GetFiles(folder, "*.*"))
            {
                string ext = Path.GetExtension(path);
                if (!ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".eml", StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    if (File.GetCreationTimeUtc(path) < cutoff)
                        File.Delete(path);
                }
                catch
                {
                }
            }
        }

        /// <summary>
        /// Current Outlook app (olk.exe): write an unsent .eml with the PDF attached and open it
        /// so subject, body, and To stay editable, then the user clicks Send there.
        /// Launch olk.exe by name so Windows uses the app alias, not Outlook 2016.
        /// </summary>
        private static bool TryNewOutlook(
            List<(string Path, string FileName)> attachments,
            string subject,
            string htmlBody,
            string plainBody,
            string cc,
            out string error)
        {
            error = "";
            string? eml = WriteUnsentEml(attachments, subject, htmlBody, plainBody, cc);
            if (eml == null)
            {
                error = "Failed to prepare the email.";
                return false;
            }

            try
            {
                var launched = DateTime.UtcNow;
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "olk.exe",
                    Arguments = "\"" + eml + "\"",
                    UseShellExecute = true
                });
                WaitUntilOutlookReady(launched);
                return true;
            }
            catch
            {
                error = "Failed to open Outlook.";
                return false;
            }
        }

        /// <summary>
        /// Hold the wait spinner until the Outlook app process is running.
        /// A short minimum keeps the circle visible when Outlook was already open.
        /// </summary>
        private static void WaitUntilOutlookReady(DateTime launchedUtc)
        {
            const int minMs = 700;
            const int maxMs = 10000;
            while ((DateTime.UtcNow - launchedUtc).TotalMilliseconds < maxMs)
            {
                int elapsed = (int)(DateTime.UtcNow - launchedUtc).TotalMilliseconds;
                if (OlkProcessIsRunning() && elapsed >= minMs)
                    return;
                Thread.Sleep(100);
            }
        }

        /// <summary>True when the current Outlook app (olk.exe) is running.</summary>
        private static bool OlkProcessIsRunning()
        {
            try
            {
                foreach (var process in System.Diagnostics.Process.GetProcessesByName("olk"))
                {
                    if (!process.HasExited)
                        return true;
                }
            }
            catch
            {
            }

            return false;
        }

        /// <summary>X-Unsent: 1 so new Outlook shows Send instead of a read-only preview.</summary>
        private static string? WriteUnsentEml(
            List<(string Path, string FileName)> attachments,
            string subject,
            string htmlBody,
            string plainBody,
            string cc)
        {
            try
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CastRightCatchInvManagement",
                    "PdfSend");
                Directory.CreateDirectory(folder);
                string stem = attachments.Count == 1
                    ? Path.GetFileNameWithoutExtension(attachments[0].FileName)
                    : "invoices";
                string emlPath = Path.Combine(
                    folder,
                    stem + "-" + Guid.NewGuid().ToString("N")[..8] + ".eml");
                string mixed = "----=_CRC_" + Guid.NewGuid().ToString("N");
                string alt = "----=_CRC_ALT_" + Guid.NewGuid().ToString("N");
                var eml = new System.Text.StringBuilder();
                eml.Append("X-Unsent: 1\r\n");
                eml.Append("MIME-Version: 1.0\r\n");
                eml.Append("To: \r\n");
                if (!string.IsNullOrWhiteSpace(cc))
                    eml.Append("Cc: ").Append(cc.Trim()).Append("\r\n");
                eml.Append("Subject: ").Append(EncodeHeader(subject)).Append("\r\n");
                eml.Append("Content-Type: multipart/mixed; boundary=\"").Append(mixed).Append("\"\r\n");
                eml.Append("\r\n");
                eml.Append("--").Append(mixed).Append("\r\n");
                if (!string.IsNullOrWhiteSpace(htmlBody))
                {
                    eml.Append("Content-Type: multipart/alternative; boundary=\"").Append(alt).Append("\"\r\n");
                    eml.Append("\r\n");
                    eml.Append("--").Append(alt).Append("\r\n");
                    eml.Append("Content-Type: text/plain; charset=utf-8\r\n");
                    eml.Append("Content-Transfer-Encoding: 8bit\r\n");
                    eml.Append("\r\n");
                    eml.Append(plainBody.Replace("\r\n", "\n").Replace("\n", "\r\n"));
                    if (!plainBody.EndsWith("\n"))
                        eml.Append("\r\n");
                    eml.Append("\r\n");
                    eml.Append("--").Append(alt).Append("\r\n");
                    eml.Append("Content-Type: text/html; charset=utf-8\r\n");
                    eml.Append("Content-Transfer-Encoding: 8bit\r\n");
                    eml.Append("\r\n");
                    eml.Append(htmlBody.Replace("\r\n", "\n").Replace("\n", "\r\n"));
                    if (!htmlBody.EndsWith("\n"))
                        eml.Append("\r\n");
                    eml.Append("--").Append(alt).Append("--\r\n");
                }
                else
                {
                    eml.Append("Content-Type: text/plain; charset=utf-8\r\n");
                    eml.Append("Content-Transfer-Encoding: 8bit\r\n");
                    eml.Append("\r\n");
                    eml.Append("\r\n");
                }

                foreach (var item in attachments)
                {
                    eml.Append("--").Append(mixed).Append("\r\n");
                    eml.Append("Content-Type: application/pdf; name=\"").Append(item.FileName).Append("\"\r\n");
                    eml.Append("Content-Transfer-Encoding: base64\r\n");
                    eml.Append("Content-Disposition: attachment; filename=\"").Append(item.FileName).Append("\"\r\n");
                    eml.Append("\r\n");
                    eml.Append(WrapBase64(File.ReadAllBytes(item.Path)));
                }

                eml.Append("--").Append(mixed).Append("--\r\n");
                File.WriteAllText(emlPath, eml.ToString(), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                return emlPath;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>ASCII subject as-is; non-ASCII as UTF-8 encoded-word so Outlook keeps the title.</summary>
        private static string EncodeHeader(string text)
        {
            text = (text ?? "").Replace("\r", " ").Replace("\n", " ");
            foreach (char c in text)
            {
                if (c < 32 || c > 126)
                    return "=?utf-8?B?" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text)) + "?=";
            }

            return text;
        }

        /// <summary>RFC 2045 base64 lines of 76 characters.</summary>
        private static string WrapBase64(byte[] content)
        {
            string b64 = Convert.ToBase64String(content);
            var wrapped = new System.Text.StringBuilder();
            for (int i = 0; i < b64.Length; i += 76)
            {
                int n = Math.Min(76, b64.Length - i);
                wrapped.Append(b64.AsSpan(i, n));
                wrapped.Append("\r\n");
            }

            return wrapped.ToString();
        }

        /// <summary>Simple MAPI compose: subject and body are editable; Send is Outlook’s own Send.</summary>
        private static bool TrySimpleMapi(
            string pdfPath,
            string fileName,
            string? displayName,
            string? kind,
            string? key,
            out string error)
        {
            error = "";
            string subject = SanitizeFileName(displayName);
            if (subject.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                subject = subject[..^4];
            if (subject.Length == 0)
                subject = Path.GetFileNameWithoutExtension(fileName);

            int code;
            try
            {
                code = SimpleMapi.Send(GetActiveWindow(), pdfPath, fileName, subject, "");
            }
            catch
            {
                error = "Failed to open Outlook.";
                return false;
            }

            if (code == SimpleMapi.Success)
            {
                TryMarkInvoiceSent(kind, key);
                return true;
            }

            if (code == SimpleMapi.UserAbort)
                return true;

            error = SimpleMapi.Describe(code);
            return false;
        }

        /// <summary>Late-bound Outlook COM so the build does not need an Office interop reference.</summary>
        private static bool TryOutlookCom(
            string pdfPath,
            string fileName,
            string? kind,
            string? key,
            out string error)
        {
            error = "";
            Type? type = Type.GetTypeFromProgID("Outlook.Application");
            if (type == null)
                return false;

            try
            {
                // Prefer the already-open Outlook 2016 window over a second hidden instance.
                object? running = GetRunningOutlook();
                object? app = running ?? Activator.CreateInstance(type);
                if (app == null)
                {
                    error = "Failed to open Outlook.";
                    return false;
                }
                // Logon only when this process started Outlook; a running session is already logged on.
                if (running == null && !EnsureMapiSession(app))
                    Warn("Failed to sign in to Outlook.");

                object? mail = Call(app, "CreateItem", 0);
                if (mail == null)
                {
                    error = "Failed to create the Outlook message.";
                    return false;
                }

                object? attachments = Get(mail, "Attachments");
                if (attachments == null)
                {
                    error = "Failed to attach the PDF.";
                    return false;
                }
                if (!TryAttach(attachments, pdfPath, fileName))
                {
                    error = "Failed to attach the PDF.";
                    return false;
                }

                // Persist the draft so Close keeps it.
                if (!TryCall(mail, "Save"))
                    Warn("Failed to save the Outlook draft.");
                // Modal Display keeps our COM refs on the stack until Send or Close finishes.
                Call(mail, "Display", true);
                bool sent = MailWasSent(app, mail, fileName);
                Pin(app, mail, kind, key);
                // delete this, it is a debugging line for send button
                MessageBox.Show(
                    sent ? "Outlook sent the message." : "Outlook did not send the message.",
                    "Send");
                if (sent)
                    TryMarkInvoiceSent(kind, key);
                return true;
            }
            catch
            {
                error = "Failed to open Outlook.";
                return false;
            }
        }

        /// <summary>Keep Application/MailItem for the rest of this session so Send can finish.</summary>
        private static void Pin(object app, object mail, string? kind, string? key)
        {
            var live = new LiveMail
            {
                App = app,
                Mail = mail,
                Kind = (kind ?? "").Trim(),
                Key = (key ?? "").Trim()
            };
            lock (LiveGate)
                Live.Add(live);
        }

        /// <summary>
        /// After modal Display, Sent is true on a live item. A thrown read usually means
        /// Outlook already moved the item to Sent Items.
        /// </summary>
        private static bool MailWasSent(object app, object mail, string fileName)
        {
            try
            {
                object? sent = Get(mail, "Sent");
                if (sent != null && Convert.ToBoolean(sent))
                    return true;
            }
            catch
            {
            }

            try
            {
                return SentFolderHasRecentAttachment(app, fileName);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>olFolderSentMail = 5. Match our PDF name on a message from the last 10 minutes.</summary>
        private static bool SentFolderHasRecentAttachment(object app, string fileName)
        {
            object? session = Get(app, "Session") ?? Call(app, "GetNamespace", "MAPI");
            if (session == null)
                return false;
            object? folder = Call(session, "GetDefaultFolder", 5);
            if (folder == null)
                return false;
            object? items = Get(folder, "Items");
            if (items == null)
                return false;
            TryCall(items, "Sort", "[SentOn]", true);
            int count = Convert.ToInt32(Get(items, "Count") ?? 0);
            DateTime cutoff = DateTime.Now.AddMinutes(-10);
            int n = Math.Min(count, 20);
            for (int i = 1; i <= n; i++)
            {
                object? item = GetItem(items, i);
                if (item == null)
                    continue;
                try
                {
                    object? sentOn = Get(item, "SentOn");
                    if (sentOn is DateTime dt && dt < cutoff)
                        continue;
                    object? atts = Get(item, "Attachments");
                    if (atts == null)
                        continue;
                    int ac = Convert.ToInt32(Get(atts, "Count") ?? 0);
                    for (int a = 1; a <= ac; a++)
                    {
                        object? att = GetItem(atts, a);
                        if (att == null)
                            continue;
                        string name = Convert.ToString(Get(att, "FileName"))
                            ?? Convert.ToString(Get(att, "DisplayName"))
                            ?? "";
                        if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                catch
                {
                }
            }

            return false;
        }

        private static object? GetItem(object collection, int index)
        {
            try
            {
                return collection.GetType().InvokeMember(
                    "Item",
                    BindingFlags.GetProperty,
                    null,
                    collection,
                    new object[] { index });
            }
            catch
            {
                return Call(collection, "Item", index);
            }
        }

        private static void TryMarkInvoiceSent(string? kind, string? key)
        {
            if (kind == null ||
                key == null ||
                !kind.Equals(DataFiles.PdfKindInvoice, StringComparison.OrdinalIgnoreCase) ||
                key.Trim().Length == 0)
                return;
            try
            {
                DataFiles.MarkInvoiceSent(key);
            }
            catch
            {
                Warn("Failed to mark the invoice as sent.");
            }
        }

        /// <summary>Running Outlook.Application, or null when 2016 is not open yet.</summary>
        private static object? GetRunningOutlook()
        {
            try
            {
                ClsidFromProgId("Outlook.Application", out Guid clsid);
                GetActiveObject(ref clsid, IntPtr.Zero, out object unk);
                return unk;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Log on to the default profile when this process started Outlook itself.</summary>
        private static bool EnsureMapiSession(object app)
        {
            try
            {
                object? session = Call(app, "GetNamespace", "MAPI");
                if (session == null)
                    return false;
                Call(session, "Logon", "", "", false, false);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Attach using the document title, then the path alone.</summary>
        private static bool TryAttach(object attachments, string pdfPath, string fileName)
        {
            try
            {
                Call(attachments, "Add", pdfPath, 1, Missing.Value, fileName);
                return true;
            }
            catch
            {
            }

            try
            {
                Call(attachments, "Add", pdfPath);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static object? Call(object target, string name, params object?[] args) =>
            target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);

        private static bool TryCall(object target, string name, params object?[] args)
        {
            try
            {
                Call(target, name, args);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Short popup for a failed Outlook step; no line numbers or COM text.</summary>
        private static void Warn(string message)
        {
            void show() => MessageBox.Show(
                message,
                "Send",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            if (UiContext != null)
                UiContext.Post(_ => show(), null);
            else
                show();
        }

        private static object? Get(object target, string name) =>
            target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null);

        /// <summary>outlook.exe /c ipm.note /a — a normal 2016 compose the user can Send.</summary>
        private static bool TryOutlookExe(
            string pdfPath,
            string fileName,
            string? kind,
            string? key,
            out string error)
        {
            error = "";
            string? exe = OutlookExePath();
            if (exe == null)
                return false;

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "/c ipm.note /a \"" + pdfPath + "\"",
                    UseShellExecute = true
                });
                WatchSentFolder(fileName, kind, key);
                return true;
            }
            catch
            {
                error = "Failed to open Outlook.";
                return false;
            }
        }

        /// <summary>After a native compose, watch Sent Items for our PDF and stamp the invoice.</summary>
        private static void WatchSentFolder(string fileName, string? kind, string? key)
        {
            var timer = new System.Windows.Forms.Timer { Interval = 1000 };
            lock (LiveGate)
                SentWatchers.Add(timer);
            int ticks = 0;
            timer.Tick += (_, _) =>
            {
                ticks++;
                try
                {
                    object? app = GetRunningOutlook();
                    if (app != null && SentFolderHasRecentAttachment(app, fileName))
                    {
                        timer.Stop();
                        timer.Dispose();
                        lock (LiveGate)
                            SentWatchers.Remove(timer);
                        // delete this, it is a debugging line for send button
                        MessageBox.Show("Outlook sent the message.", "Send");
                        TryMarkInvoiceSent(kind, key);
                        return;
                    }
                }
                catch
                {
                }

                if (ticks > 1800)
                {
                    timer.Stop();
                    timer.Dispose();
                    lock (LiveGate)
                        SentWatchers.Remove(timer);
                }
            };
            timer.Start();
        }

        /// <summary>Installed OUTLOOK.EXE from the App Paths registry, if present.</summary>
        private static string? OutlookExePath()
        {
            foreach (string key in new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\OUTLOOK.EXE",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\OUTLOOK.EXE"
            })
            {
                using var hive = Registry.LocalMachine.OpenSubKey(key);
                string? path = hive?.GetValue("") as string;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    return path;
            }

            return null;
        }

        private sealed class LiveMail
        {
            public object App = null!;
            public object Mail = null!;
            public string Kind = "";
            public string Key = "";
        }

        [DllImport("ole32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "CLSIDFromProgID", PreserveSig = false)]
        private static extern void ClsidFromProgId([MarshalAs(UnmanagedType.LPWStr)] string progId, out Guid clsid);

        [DllImport("oleaut32.dll", ExactSpelling = true, EntryPoint = "GetActiveObject", PreserveSig = false)]
        private static extern void GetActiveObject(ref Guid rclsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object unk);

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();
    }
}
