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
        private static readonly Guid ApplicationEvents11 = new("0006300E-0000-0000-C000-000000000046");
        private const int ItemSendDispId = 0xF002;
        private static SynchronizationContext? UiContext;
        private static object? HookedApp;

        /// <summary>Open a blank Outlook compose window with <paramref name="pdfPath"/> attached as <paramref name="displayName"/>.</summary>
        public static bool TryCompose(
            string pdfPath,
            string? displayName,
            string? kind,
            string? key,
            out string error)
        {
            error = "";
            UiContext ??= SynchronizationContext.Current;
            if (!File.Exists(pdfPath))
            {
                error = "The PDF could not be found.";
                return false;
            }

            string fileName = AttachmentFileName(pdfPath, displayName);
            string attach = CopyForSend(pdfPath, fileName) ?? pdfPath;
            if (TryOutlookCom(attach, fileName, kind, key, out string comError))
                return true;
            if (TryOutlookExe(attach, out string exeError))
                return true;

            error = comError.Length > 0
                ? comError
                : exeError.Length > 0
                    ? exeError
                    : "Outlook is not installed on this PC.";
            return false;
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
            foreach (string path in Directory.GetFiles(folder, "*.pdf"))
            {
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

                // Persist the draft so Close keeps it. Do not drop COM refs on Inspector.Close:
                // that event also fires during Send and releasing then deletes the message.
                if (!TryCall(mail, "Save"))
                    Warn("Failed to save the Outlook draft.");
                Call(mail, "Display", false);
                Pin(app, mail, kind, key);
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
            try
            {
                live.EntryId = Convert.ToString(Get(mail, "EntryID")) ?? "";
            }
            catch
            {
                Warn("Failed to load the Outlook message.");
            }

            lock (LiveGate)
                Live.Add(live);
            EnsureItemSendHook(app);
        }

        /// <summary>Listen once on this Outlook instance for the user clicking Send.</summary>
        private static void EnsureItemSendHook(object app)
        {
            lock (LiveGate)
            {
                if (ReferenceEquals(HookedApp, app))
                    return;
                try
                {
                    ComEventsHelper.Combine(app, ApplicationEvents11, ItemSendDispId, new ItemSendHandler(OnItemSend));
                    HookedApp = app;
                }
                catch
                {
                    Warn("Failed to watch Outlook Send.");
                }
            }
        }

        /// <summary>Outlook ItemSend: never set Cancel. Stamp invoice Status after a real send.</summary>
        private static void OnItemSend(object item, ref bool cancel)
        {
            cancel = false;
            // delete this, it is a debugging line for send button
            Warn("Item attempt send");
            LiveMail? match = null;
            lock (LiveGate)
            {
                string entryId = "";
                try
                {
                    entryId = Convert.ToString(Get(item, "EntryID")) ?? "";
                }
                catch
                {
                }

                foreach (var live in Live)
                {
                    if (entryId.Length > 0 &&
                        live.EntryId.Length > 0 &&
                        entryId.Equals(live.EntryId, StringComparison.OrdinalIgnoreCase))
                    {
                        match = live;
                        break;
                    }

                    if (SameCom(live.Mail, item))
                    {
                        match = live;
                        break;
                    }
                }
            }

            if (match == null ||
                !match.Kind.Equals(DataFiles.PdfKindInvoice, StringComparison.OrdinalIgnoreCase) ||
                match.Key.Length == 0)
                return;

            string invoice = match.Key;
            void stamp()
            {
                try
                {
                    DataFiles.MarkInvoiceSent(invoice);
                }
                catch
                {
                    Warn("Failed to mark the invoice as sent.");
                }
            }
            if (UiContext != null)
                UiContext.Post(_ => stamp(), null);
            else
                stamp();
        }

        private static bool SameCom(object left, object right)
        {
            IntPtr a = IntPtr.Zero;
            IntPtr b = IntPtr.Zero;
            try
            {
                a = Marshal.GetIUnknownForObject(left);
                b = Marshal.GetIUnknownForObject(right);
                return a == b;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (a != IntPtr.Zero)
                    Marshal.Release(a);
                if (b != IntPtr.Zero)
                    Marshal.Release(b);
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

        /// <summary>outlook.exe /a when COM is unavailable (new Outlook, or Outlook not registered).</summary>
        private static bool TryOutlookExe(string pdfPath, out string error)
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
                    Arguments = "/a \"" + pdfPath + "\"",
                    UseShellExecute = false
                });
                return true;
            }
            catch
            {
                error = "Failed to open Outlook.";
                return false;
            }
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
            public string EntryId = "";
        }

        private delegate void ItemSendHandler(
            [MarshalAs(UnmanagedType.IDispatch)] object item,
            [MarshalAs(UnmanagedType.VariantBool)] ref bool cancel);

        [DllImport("ole32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "CLSIDFromProgID", PreserveSig = false)]
        private static extern void ClsidFromProgId([MarshalAs(UnmanagedType.LPWStr)] string progId, out Guid clsid);

        [DllImport("oleaut32.dll", ExactSpelling = true, EntryPoint = "GetActiveObject", PreserveSig = false)]
        private static extern void GetActiveObject(ref Guid rclsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object unk);
    }
}
