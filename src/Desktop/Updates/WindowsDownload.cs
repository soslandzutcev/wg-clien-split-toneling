using System;
using System.Runtime.InteropServices;

namespace WGSplit
{
    // Let Windows Attachment Services apply download-zone and antivirus policies before launch.
    internal static class WindowsDownload
    {
        [ComImport, Guid("73DB1241-1E85-4581-8E4F-A81E1D0F8C57"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAttachmentExecute
        {
            void SetClientTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetClientGuid(ref Guid guid);
            void SetLocalPath([MarshalAs(UnmanagedType.LPWStr)] string path);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void SetSource([MarshalAs(UnmanagedType.LPWStr)] string source);
            void SetReferrer([MarshalAs(UnmanagedType.LPWStr)] string referrer);
            void CheckPolicy();
            void Prompt(IntPtr parent, uint prompt, out uint action);
            void Save();
        }

        public static void Save(string path, string source)
        {
            var type = Type.GetTypeFromCLSID(new Guid("4125DD96-E03A-4103-8F70-E0597D803B9C"), true);
            var attachment = (IAttachmentExecute)Activator.CreateInstance(type);
            try
            {
                attachment.SetLocalPath(path);
                attachment.SetSource(source);
                attachment.Save();
            }
            finally { Marshal.FinalReleaseComObject(attachment); }
        }
    }
}
