using System.Runtime.InteropServices;

namespace CastRightCatchInvManagement
{
    /// <summary>
    /// Simple MAPI (what Explorer / Word use): open the mail client with subject, body, and a file attached.
    /// The user can edit To, subject, and body, then Send or Cancel.
    /// </summary>
    internal static class SimpleMapi
    {
        public const int Success = 0;
        public const int UserAbort = 1;

        private const int MapiLogonUi = 0x00000001;
        private const int MapiDialog = 0x00000008;

        /// <summary>Show the Outlook compose window. Returns Success, UserAbort, or a MAPI error code.</summary>
        public static int Send(
            IntPtr hwnd,
            string pdfPath,
            string fileName,
            string subject,
            string body)
        {
            var file = new MapiFileDesc
            {
                position = -1,
                pathName = pdfPath,
                fileName = fileName
            };
            IntPtr files = Marshal.AllocHGlobal(Marshal.SizeOf<MapiFileDesc>());
            try
            {
                Marshal.StructureToPtr(file, files, fDeleteOld: false);
                var message = new MapiMessage
                {
                    subject = subject ?? "",
                    noteText = body ?? "",
                    fileCount = 1,
                    files = files
                };
                return MAPISendMail(IntPtr.Zero, hwnd, message, MapiDialog | MapiLogonUi, 0);
            }
            finally
            {
                Marshal.DestroyStructure<MapiFileDesc>(files);
                Marshal.FreeHGlobal(files);
            }
        }

        /// <summary>Short phrase for a MAPI error code (no line numbers).</summary>
        public static string Describe(int code) =>
            code switch
            {
                Success => "",
                UserAbort => "",
                2 => "Failed to send the email.",
                3 => "Failed to sign in to Outlook.",
                11 => "Failed to attach the PDF.",
                12 => "Failed to attach the PDF.",
                26 => "Outlook does not support this send.",
                _ => "Failed to open Outlook."
            };

        [DllImport("mapi32.dll", CharSet = CharSet.Ansi)]
        private static extern int MAPISendMail(
            IntPtr session,
            IntPtr uiParam,
            MapiMessage message,
            int flags,
            int reserved);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private class MapiMessage
        {
            public int reserved;
            public string subject = "";
            public string noteText = "";
            public string? messageType;
            public string? dateReceived;
            public string? conversationID;
            public int flags;
            public IntPtr originator;
            public int recipCount;
            public IntPtr recips;
            public int fileCount;
            public IntPtr files;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct MapiFileDesc
        {
            public int reserved;
            public int flags;
            public int position;
            public string pathName;
            public string fileName;
            public IntPtr fileType;
        }
    }
}
