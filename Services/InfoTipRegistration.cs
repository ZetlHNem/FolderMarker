using System;
using System.IO;
using Microsoft.Win32;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>
    /// Registers FolderMarker's classic Shell extensions per user.
    /// </summary>
    internal static class InfoTipRegistration
    {
        internal const string ClassId = "{6F1D3A2B-8C7E-4B1A-9E25-3D5C8A0F7B48}";
        internal const string PropertyPageClassId = "{6F1D3A2C-8C7E-4B1A-9E25-3D5C8A0F7B49}";

        private const string InfoTipShellExtensionId = "{00021500-0000-0000-C000-000000000046}";
        private const string ClassesRoot = @"Software\Classes";
        private const string ClassKey = ClassesRoot + @"\CLSID\" + ClassId;
        private const string PropertyPageClassKey = ClassesRoot + @"\CLSID\" + PropertyPageClassId;

        private static readonly string[] ShellAssociationKeys =
        {
            ClassesRoot + @"\Directory\shellex\" + InfoTipShellExtensionId,
            ClassesRoot + @"\Folder\shellex\" + InfoTipShellExtensionId
        };

        private static readonly string[] PropertySheetAssociationKeys =
        {
            ClassesRoot + @"\Directory\shellex\PropertySheetHandlers\" + PropertyPageClassId,
            ClassesRoot + @"\Folder\shellex\PropertySheetHandlers\" + PropertyPageClassId
        };

        internal static void Register(string appDirectory)
        {
            if (string.IsNullOrWhiteSpace(appDirectory))
                throw new ArgumentException("应用目录不能为空。", nameof(appDirectory));

            string dll = Path.Combine(appDirectory, "FolderMarker.Shell.dll");
            if (!File.Exists(dll))
                throw new FileNotFoundException("找不到 FolderMarker Shell 扩展。", dll);

            using (RegistryKey classes = Registry.CurrentUser.CreateSubKey(ClassesRoot))
            {
                if (classes == null)
                    throw new InvalidOperationException("无法打开当前用户的 Shell 注册表。");

                RegisterComClass(classes, ClassKey, "FolderMarker folder note hover tip", dll);
                RegisterComClass(classes, PropertyPageClassKey, "FolderMarker folder note property page", dll);

                foreach (string keyPath in ShellAssociationKeys)
                {
                    using RegistryKey association = classes.CreateSubKey(ToRelativePath(keyPath));
                    if (association == null)
                        throw new InvalidOperationException("无法创建资源管理器悬停提示关联。");
                    association.SetValue("", ClassId, RegistryValueKind.String);
                }

                foreach (string keyPath in PropertySheetAssociationKeys)
                {
                    using RegistryKey association = classes.CreateSubKey(ToRelativePath(keyPath));
                    if (association == null)
                        throw new InvalidOperationException("无法创建文件夹属性页关联。");
                    association.SetValue("", PropertyPageClassId, RegistryValueKind.String);
                }
            }
        }

        private static void RegisterComClass(RegistryKey classes, string classKey,
            string description, string dll)
        {
            using RegistryKey registration = classes.CreateSubKey(ToRelativePath(classKey));
            if (registration == null)
                throw new InvalidOperationException("无法创建 Shell COM 注册项。");
            registration.SetValue("", description, RegistryValueKind.String);

            using RegistryKey server = registration.CreateSubKey("InprocServer32");
            if (server == null)
                throw new InvalidOperationException("无法创建 Shell COM 服务器注册项。");
            server.SetValue("", dll, RegistryValueKind.String);
            server.SetValue("ThreadingModel", "Apartment", RegistryValueKind.String);
        }

        private static string ToRelativePath(string fullPath)
        {
            return fullPath.Substring(ClassesRoot.Length + 1);
        }

        internal static bool IsRegisteredTo(string appDirectory)
        {
            try
            {
                string dll = Path.GetFullPath(Path.Combine(appDirectory, "FolderMarker.Shell.dll"));
                using RegistryKey server = Registry.CurrentUser.OpenSubKey(ClassKey + @"\InprocServer32");
                string registered = server?.GetValue("") as string;
                return !string.IsNullOrWhiteSpace(registered)
                    && string.Equals(Path.GetFullPath(registered), dll, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        internal static void Unregister()
        {
            try
            {
                using RegistryKey classes = Registry.CurrentUser.OpenSubKey(ClassesRoot, writable: true);
                if (classes == null) return;

                foreach (string keyPath in ShellAssociationKeys)
                {
                    string relative = ToRelativePath(keyPath);
                    using RegistryKey association = classes.OpenSubKey(relative, writable: true);
                    string current = association?.GetValue("") as string;
                    if (string.Equals(current, ClassId, StringComparison.OrdinalIgnoreCase))
                        classes.DeleteSubKey(relative, throwOnMissingSubKey: false);
                }

                foreach (string keyPath in PropertySheetAssociationKeys)
                {
                    classes.DeleteSubKeyTree(ToRelativePath(keyPath), throwOnMissingSubKey: false);
                }

                DeleteComClass(classes, ClassKey);
                DeleteComClass(classes, PropertyPageClassKey);
            }
            catch
            {
                // Uninstall must stay best effort. A stale shell association cannot
                // prevent the rest of the application from being removed.
            }
        }

        private static void DeleteComClass(RegistryKey classes, string classKey)
        {
            string relative = ToRelativePath(classKey);
            using RegistryKey server = classes.OpenSubKey(relative + @"\InprocServer32", writable: false);
            if (server?.GetValue("") is string)
                classes.DeleteSubKeyTree(relative, throwOnMissingSubKey: false);
        }
    }
}
