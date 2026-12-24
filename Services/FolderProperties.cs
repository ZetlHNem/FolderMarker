using System;
using System.IO;
using System.Runtime.InteropServices;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>
    /// Opens the native Windows property sheet for a folder.
    /// Folder comments exposed by the Shell are read from the same System.Comment
    /// value that backs desktop.ini InfoTip, so the Details page is the most useful
    /// page to inspect when the OS exposes that property.
    /// </summary>
    internal static class FolderProperties
    {
        private const uint ShopFilePath = 0x0002;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SHObjectProperties(
            IntPtr hwnd,
            uint shopObjectType,
            string objectPath,
            string propertyPage);

        internal static bool TryOpenDetails(string folderPath, out string error)
        {
            error = string.Empty;
            try
            {
                string fullPath = Path.GetFullPath(folderPath ?? string.Empty);
                if (!Directory.Exists(fullPath))
                {
                    error = "目标文件夹不存在或无法访问。";
                    return false;
                }

                // "Details" is the Shell property page that can expose System.Comment.
                // If a Windows build has no Details page for folders, the Shell simply
                // falls back to its normal property sheet without changing the folder.
                if (!SHObjectProperties(IntPtr.Zero, ShopFilePath, fullPath, "Details"))
                {
                    int win32Error = Marshal.GetLastWin32Error();
                    error = win32Error == 0
                        ? "Windows 没有打开文件夹属性窗口。"
                        : "Windows 没有打开文件夹属性窗口（错误码 " + win32Error + "）。";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = "打开文件夹属性失败：" + ex.Message;
                return false;
            }
        }
    }
}
