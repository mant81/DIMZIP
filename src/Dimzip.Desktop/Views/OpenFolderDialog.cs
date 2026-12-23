using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Dimzip.Desktop.Views;

// WPF on Framework has no folder picker. Use the Windows shell to retain multi-selection.
internal sealed class OpenFolderDialog
{
    public string Title { get; set; } = "";
    public string? InitialDirectory { get; set; }
    public bool Multiselect { get; set; }
    public string[] FolderNames { get; private set; } = [];
    public string FolderName => FolderNames[0];

    public bool ShowDialog(Window owner)
    {
        const uint pickFolders = 0x20, forceFileSystem = 0x40, allowMultiSelect = 0x200;
        const int cancelled = unchecked((int)0x800704C7);
        var dialog = (IFileOpenDialog)new FileOpenDialog();
        try
        {
            dialog.GetOptions(out var options);
            dialog.SetOptions(options | pickFolders | forceFileSystem | (Multiselect ? allowMultiSelect : 0u));
            dialog.SetTitle(Title);
            if (!string.IsNullOrEmpty(InitialDirectory))
            {
                var iid = typeof(IShellItem).GUID;
                if (SHCreateItemFromParsingName(InitialDirectory!, IntPtr.Zero, ref iid, out var folder) >= 0)
                {
                    try { dialog.SetFolder(folder); }
                    finally { Marshal.ReleaseComObject(folder); }
                }
            }
            var result = dialog.Show(new WindowInteropHelper(owner).EnsureHandle());
            if (result == cancelled) return false;
            Marshal.ThrowExceptionForHR(result);
            dialog.GetResults(out var items);
            try
            {
                items.GetCount(out var count);
                FolderNames = new string[count];
                for (uint i = 0; i < count; i++)
                {
                    items.GetItemAt(i, out var item);
                    try { item.GetDisplayName(0x80058000 /* SIGDN_FILESYSPATH */, out FolderNames[i]); }
                    finally { Marshal.ReleaseComObject(item); }
                }
                return count > 0;
            }
            finally { Marshal.ReleaseComObject(items); }
        }
        finally { Marshal.ReleaseComObject(dialog); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialog { }

    // Unused entries keep the inherited COM vtable slots in order.
    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes();
        void SetFileTypeIndex();
        void GetFileTypeIndex();
        void Advise();
        void Unadvise();
        void SetOptions(uint flags);
        void GetOptions(out uint flags);
        void SetDefaultFolder();
        void SetFolder(IShellItem folder);
        void GetFolder();
        void GetCurrentSelection();
        void SetFileName();
        void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel();
        void SetFileNameLabel();
        void GetResult();
        void AddPlace();
        void SetDefaultExtension();
        void Close();
        void SetClientGuid();
        void ClearClientData();
        void SetFilter();
        void GetResults(out IShellItemArray items);
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler();
        void GetPropertyStore();
        void GetPropertyDescriptionList();
        void GetAttributes();
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItem item);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        void GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string path);
    }
}
