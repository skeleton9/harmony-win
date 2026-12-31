using System.Runtime.InteropServices;
using OleData = System.Runtime.InteropServices.ComTypes.IDataObject;

// Use the Windows shell's CF_HDROP provider, without changing the clipboard.
internal static class ShellDrop
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr pidl, uint flags, IntPtr attributes);

    [DllImport("shell32.dll", ExactSpelling = true)]
    static extern int SHCreateShellItemArrayFromIDLists(uint count, IntPtr[] children, out IShellItemArray items);

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemArray
    {
        void BindToHandler(IntPtr context, in Guid handler, in Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out OleData data);
    }

    internal static DataObject Create(string[] paths)
    {
        var ids = new IntPtr[paths.Length];
        try
        {
            for (int i = 0; i < paths.Length; ++i)
                Marshal.ThrowExceptionForHR(SHParseDisplayName(paths[i], IntPtr.Zero, out ids[i], 0, IntPtr.Zero));
            Marshal.ThrowExceptionForHR(SHCreateShellItemArrayFromIDLists((uint)ids.Length, ids, out var items));
            items.BindToHandler(IntPtr.Zero, new Guid("b8c0bd9f-ed24-455c-83e6-d5390c4fe8c4"),
                typeof(OleData).GUID, out var data);
            return new DataObject(data);
        }
        finally
        {
            foreach (var id in ids) Marshal.FreeCoTaskMem(id);
        }
    }
}
