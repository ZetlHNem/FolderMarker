using System;
using System.IO;
using Microsoft.Win32;
using FolderMarker.WinUI3.Services;

internal static class Program
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    private static int Main()
    {
        string key = @"Software\FolderMarker-Tests-" + Guid.NewGuid().ToString("N");
        try
        {
            using var classes = Registry.CurrentUser.CreateSubKey(key);
            string first = @"C:\Test Application\FolderMarker";
            ClassicIconRegistration.Register(classes, first);
            using (var server = classes.OpenSubKey(ClassicIconRegistration.ClassKey + @"\InprocServer32"))
            {
                Check(server?.GetValue("") as string == Path.Combine(first, "FolderMarker.Shell.dll"), "in-process activation uses the exact installed native DLL");
                Check(server.GetValue("ThreadingModel") as string == "Apartment", "classic handler registers STA threading");
            }
            ClassicIconRegistration.Register(classes, @"D:\Moved Application");
            using (var server = classes.OpenSubKey(ClassicIconRegistration.ClassKey + @"\InprocServer32"))
                Check(server.GetValue("") as string == @"D:\Moved Application\FolderMarker.Shell.dll", "reinstallation updates the handler path");
            using (var neighbor = classes.CreateSubKey(@"CLSID\Unrelated")) neighbor.SetValue("Keep", 1);
            ClassicIconRegistration.Unregister(classes);
            using (var removed = classes.OpenSubKey(ClassicIconRegistration.ClassKey)) Check(removed == null, "uninstall removes the owned COM registration");
            using (var neighbor = classes.OpenSubKey(@"CLSID\Unrelated")) Check((int)neighbor.GetValue("Keep") == 1, "uninstall preserves unrelated registrations");
            ClassicIconRegistration.Unregister(classes);
            Check(true, "unregistration is idempotent");
            Console.WriteLine("RESULT: 6 passed; only isolated test registry key used");
            return 0;
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(key, false); }
    }
}
