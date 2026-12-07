using System.IO;
using Microsoft.Win32;

namespace FolderMarker.WinUI3.Services
{
    internal static class ClassicIconRegistration
    {
        internal const string ClassId = "{6F1D3A29-8C7E-4B1A-9E25-3D5C8A0F7B46}";
        internal const string ClassKey = @"CLSID\" + ClassId;

        // classes is HKCU\Software\Classes in production and an isolated test key in tests.
        internal static void Register(RegistryKey classes, string appDirectory)
        {
            using var registration = classes.CreateSubKey(ClassKey);
            registration.SetValue("", "FolderMarker custom folder icon", RegistryValueKind.String);
            using var server = registration.CreateSubKey("InprocServer32");
            server.SetValue("", Path.Combine(appDirectory, "FolderMarker.Shell.dll"), RegistryValueKind.String);
            server.SetValue("ThreadingModel", "Apartment", RegistryValueKind.String);
        }

        internal static void Unregister(RegistryKey classes) => classes.DeleteSubKeyTree(ClassKey, false);
    }
}
