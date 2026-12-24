using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
struct PROPERTYKEY { public Guid fmtid; public uint pid; }

[StructLayout(LayoutKind.Explicit, Size = 16)]
struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr pwszVal; }

[StructLayout(LayoutKind.Sequential)]
struct SHFOLDERCUSTOMSETTINGS
{
    public uint dwSize; public uint dwMask; public IntPtr pvid;
    public IntPtr pszWebViewTemplate; public uint cchWebViewTemplate;
    public IntPtr pszWebViewTemplateVersion; public IntPtr pszInfoTip; public uint cchInfoTip;
    public IntPtr pclsid; public uint dwFlags; public IntPtr pszIconFile;
    public uint cchIconFile; public int iIconIndex; public IntPtr pszLogo; public uint cchLogo;
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
    [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
    [PreserveSig] int Commit();
}

static class Native
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    public static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindCtx, uint flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    public static extern int SHGetSetFolderCustomSettings(ref SHFOLDERCUSTOMSETTINGS settings, string path, uint readWrite);
    [DllImport("ole32.dll", PreserveSig = true)] public static extern int PropVariantClear(ref PROPVARIANT value);
}

class Program
{
    static readonly PROPERTYKEY Comment = new() { fmtid = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), pid = 6 };
    static void Check(int hr, string operation) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); Console.WriteLine($"{operation}: S_OK"); }
    static string ReadSystemComment(string path)
    {
        Guid iid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
        Check(Native.SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out var store), "SHGetPropertyStore (read-only)");
        var key = Comment;
        try
        {
            int hr = store.GetValue(ref key, out var value);
            Check(hr, "IPropertyStore.GetValue(System.Comment)");
            try { return value.vt switch { 0 => "<empty>", 31 => Marshal.PtrToStringUni(value.pwszVal) ?? "<null>", _ => $"<unsupported VARTYPE {value.vt}>" }; }
            finally { Native.PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }
    static string TryWriteSystemComment(string path, string text)
    {
        Guid iid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
        Check(Native.SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 2, ref iid, out var store), "SHGetPropertyStore (GPS_READWRITE)");
        var key = Comment;
        var value = new PROPVARIANT { vt = 31, pwszVal = Marshal.StringToCoTaskMemUni(text) };
        try
        {
            Check(store.SetValue(ref key, ref value), "IPropertyStore.SetValue(System.Comment)");
            Check(store.Commit(), "IPropertyStore.Commit");
            return "<written>";
        }
        finally { Native.PropVariantClear(ref value); Marshal.ReleaseComObject(store); }
    }    static string ReadInfoTip(string path)
    {
        var buffer = Marshal.AllocHGlobal(4096 * 2);
        try
        {
            Marshal.WriteInt16(buffer, 0);
            var settings = new SHFOLDERCUSTOMSETTINGS { dwSize = (uint)Marshal.SizeOf<SHFOLDERCUSTOMSETTINGS>(), dwMask = 4, pszInfoTip = buffer, cchInfoTip = 4096 };
            Check(Native.SHGetSetFolderCustomSettings(ref settings, path, 1), "SHGetSetFolderCustomSettings(FCS_READ)");
            return Marshal.PtrToStringUni(buffer) ?? "<null>";
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    static int Main(string[] args)
    {
        if (args.Length != 1 || !Directory.Exists(args[0])) { Console.Error.WriteLine("Pass an existing scratch folder path."); return 2; }
        string folder = args[0]; string text = "FolderMarker native comment probe " + Guid.NewGuid().ToString("N");
        Console.WriteLine("Scratch folder: " + folder);
        var textPtr = Marshal.StringToHGlobalUni(text);
        try
        {
            var settings = new SHFOLDERCUSTOMSETTINGS { dwSize = (uint)Marshal.SizeOf<SHFOLDERCUSTOMSETTINGS>(), dwMask = 4, pszInfoTip = textPtr, cchInfoTip = 0 };
            Check(Native.SHGetSetFolderCustomSettings(ref settings, folder, 2), "SHGetSetFolderCustomSettings(FCS_FORCEWRITE)");
        }
        finally { Marshal.FreeHGlobal(textPtr); }
        Console.WriteLine("InfoTip readback: " + ReadInfoTip(folder));
        try { Console.WriteLine("System.Comment readback: " + ReadSystemComment(folder)); }
        catch (Exception e) { Console.WriteLine($"System.Comment read failed: {e.GetType().Name}; HRESULT=0x{e.HResult:X8}; {e.Message}"); }
        try { Console.WriteLine("Direct System.Comment write: " + TryWriteSystemComment(folder, "Direct property-store write " + Guid.NewGuid().ToString("N"))); }
        catch (Exception e) { Console.WriteLine($"Direct System.Comment write failed: {e.GetType().Name}; HRESULT=0x{e.HResult:X8}; {e.Message}"); }
        try { Console.WriteLine("Final InfoTip readback: " + ReadInfoTip(folder)); }
        catch (Exception e) { Console.WriteLine($"Final InfoTip read failed: {e.GetType().Name}; HRESULT=0x{e.HResult:X8}; {e.Message}"); }
        try { Console.WriteLine("Final System.Comment readback: " + ReadSystemComment(folder)); }
        catch (Exception e) { Console.WriteLine($"Final System.Comment read failed: {e.GetType().Name}; HRESULT=0x{e.HResult:X8}; {e.Message}"); }
        return 0;
    }
}
