using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>
    /// Toggles the native System.Comment column in the Explorer view that contains
    /// the folder being annotated. It preserves the view's existing visible columns.
    /// </summary>
    internal static class ExplorerCommentColumn
    {
        private const uint CmEnumAll = 0x00000001;
        private const uint CmEnumVisible = 0x00000002;
        private const uint CmColumnInfoMaskAll = 0x0000001F;
        private const uint CmMaskState = 0x00000010;
        private const uint CmStateVisible = 0x00000001;
        private const int MaxVisibleColumns = 512;
        private const int WaitAttempts = 28;
        private const int WaitMilliseconds = 200;

        private static readonly Guid FolderViewService = new("CDE725B0-CCC9-4519-917E-325D72FAB4CE");
        private static readonly Guid ColumnManagerIid = new("D8EC27BB-3F3B-4042-B10A-4ACFD924D453");
        private static readonly PropertyKey CommentProperty = new()
        {
            FormatId = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"),
            PropertyId = 6
        };

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            public Guid FormatId;
            public uint PropertyId;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CmColumnInfo
        {
            public uint Size;
            public uint Mask;
            public uint State;
            public uint Width;
            public uint DefaultWidth;
            public uint IdealWidth;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Name;
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProviderNative
        {
            [PreserveSig]
            int QueryService(ref Guid service, ref Guid iid, out IntPtr result);
        }

        // Keep the native vtable order: SetColumnInfo, GetColumnInfo,
        // GetColumnCount, GetColumns, SetColumns.
        [ComImport, Guid("D8EC27BB-3F3B-4042-B10A-4ACFD924D453"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IColumnManagerNative
        {
            [PreserveSig] int SetColumnInfo(ref PropertyKey key, ref CmColumnInfo info);
            [PreserveSig] int GetColumnInfo(ref PropertyKey key, ref CmColumnInfo info);
            [PreserveSig] int GetColumnCount(uint flags, out uint count);
            [PreserveSig] int GetColumns(uint flags, IntPtr keys, uint count);
            [PreserveSig] int SetColumns(IntPtr keys, uint count);
        }

        internal sealed class ApplyResult
        {
            internal bool Succeeded { get; init; }
            internal bool OpenedExplorer { get; init; }
            internal int UpdatedViews { get; init; }
            internal string Error { get; init; } = string.Empty;
            internal string Warning { get; init; } = string.Empty;
        }

        /// <summary>The Explorer folder whose rows contain the item folder.</summary>
        internal static string GetContainingFolder(string itemFolder)
        {
            string item = NormalizePath(itemFolder);
            string parent = Directory.GetParent(item)?.FullName;
            return NormalizePath(string.IsNullOrWhiteSpace(parent) ? item : parent);
        }

        internal static Task<ApplyResult> SetVisibleForItemAsync(string itemFolder, bool visible)
        {
            string viewFolder;
            try { viewFolder = GetContainingFolder(itemFolder); }
            catch (Exception ex)
            {
                return Task.FromResult(new ApplyResult { Error = "无法确定此文件夹所在的资源管理器目录：" + ex.Message });
            }
            return Task.Run(() => SetVisibleForView(viewFolder, visible));
        }

        private static ApplyResult SetVisibleForView(string viewFolder, bool visible)
        {
            ScanResult scan = ApplyToOpenViews(viewFolder, visible);
            if (scan.MatchedViews > 0)
                return MakeResult(scan, openedExplorer: false);
            if (!string.IsNullOrEmpty(scan.EnumerationError))
                return new ApplyResult { Error = scan.EnumerationError };

            bool openedExplorer;
            try
            {
                var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                start.ArgumentList.Add(viewFolder);
                Process.Start(start);
                openedExplorer = true;
            }
            catch (Exception ex)
            {
                return new ApplyResult { Error = "无法打开目标资源管理器目录：" + ex.Message };
            }

            for (int attempt = 0; attempt < WaitAttempts; attempt++)
            {
                Thread.Sleep(WaitMilliseconds);
                scan = ApplyToOpenViews(viewFolder, visible);
                if (scan.MatchedViews > 0)
                    return MakeResult(scan, openedExplorer);
                if (!string.IsNullOrEmpty(scan.EnumerationError))
                    return new ApplyResult { OpenedExplorer = openedExplorer, Error = scan.EnumerationError };
            }

            return new ApplyResult
            {
                OpenedExplorer = openedExplorer,
                Error = "已打开目标目录，但资源管理器视图尚未就绪；请稍等后重新保存。"
            };
        }

        private readonly struct ColumnStateSnapshot
        {
            internal readonly PropertyKey Key;
            internal readonly uint State;
            internal ColumnStateSnapshot(PropertyKey key, uint state) { Key = key; State = state; }
        }

        private sealed class ScanResult
        {
            internal int MatchedViews;
            internal int UpdatedViews;
            internal readonly List<string> Errors = new();
            internal string EnumerationError = string.Empty;
        }

        private static ApplyResult MakeResult(ScanResult scan, bool openedExplorer)
        {
            bool succeeded = scan.UpdatedViews > 0;
            string error = succeeded || scan.Errors.Count == 0
                ? string.Empty
                : string.Join(Environment.NewLine, scan.Errors);
            string warning = succeeded && scan.Errors.Count > 0
                ? string.Join(Environment.NewLine, scan.Errors)
                : string.Empty;
            return new ApplyResult
            {
                Succeeded = succeeded,
                OpenedExplorer = openedExplorer,
                UpdatedViews = scan.UpdatedViews,
                Error = error,
                Warning = warning
            };
        }

        private static ScanResult ApplyToOpenViews(string targetView, bool visible)
        {
            var result = new ScanResult();
            object shell = null;
            object windows = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType == null) throw new InvalidOperationException("Shell.Application 不可用。");
                shell = Activator.CreateInstance(shellType);
                windows = Invoke(shell, "Windows", BindingFlags.InvokeMethod);
                int count = Convert.ToInt32(GetProperty(windows, "Count"), CultureInfo.InvariantCulture);

                for (int i = 0; i < count; i++)
                {
                    object browser = null;
                    try
                    {
                        browser = Invoke(windows, "Item", BindingFlags.InvokeMethod, i);
                        if (browser == null) continue;
                        string path = ReadFolderPath(browser);
                        if (!PathsEqual(path, targetView)) continue;

                        result.MatchedViews++;
                        if (TrySetViewColumn(browser, visible, out string error))
                            result.UpdatedViews++;
                        else if (!string.IsNullOrWhiteSpace(error))
                            result.Errors.Add(error);
                    }
                    catch (Exception ex)
                    {
                        result.Errors.Add("处理资源管理器窗口失败：" + ex.Message);
                    }
                    finally { ReleaseCom(browser); }
                }
            }
            catch (Exception ex)
            {
                result.EnumerationError = "无法检查资源管理器窗口：" + ex.Message;
            }
            finally
            {
                ReleaseCom(windows);
                ReleaseCom(shell);
            }
            return result;
        }

        private static bool TrySetViewColumn(object browser, bool visible, out string error)
        {
            error = string.Empty;
            object document = null;
            IColumnManagerNative manager = null;
            try
            {
                document = GetProperty(browser, "Document");
                manager = QueryColumnManager(document, browser);
                if (manager == null)
                {
                    error = "资源管理器没有提供列管理接口；无法修改此视图。";
                    return false;
                }

                PropertyKey comment = CommentProperty;
                var info = new CmColumnInfo
                {
                    Size = (uint)Marshal.SizeOf<CmColumnInfo>(),
                    Mask = CmColumnInfoMaskAll,
                    Name = string.Empty
                };
                int infoHr = manager.GetColumnInfo(ref comment, ref info);
                if (infoHr < 0)
                {
                    error = "资源管理器不支持“备注”列（HRESULT 0x" + infoHr.ToString("X8") + "）。";
                    return false;
                }

                bool wasVisible = (info.State & CmStateVisible) != 0;
                if (wasVisible == visible) return true;

                // Most Explorer views accept a one-column visibility update directly.
                // Verify the visible-column set and use SetColumns only as a compatibility fallback.
                var desiredInfo = new CmColumnInfo
                {
                    Size = (uint)Marshal.SizeOf<CmColumnInfo>(),
                    Mask = CmMaskState,
                    State = visible ? info.State | CmStateVisible : info.State & ~CmStateVisible,
                    Name = string.Empty
                };
                int directHr = manager.SetColumnInfo(ref comment, ref desiredInfo);
                if (directHr >= 0
                    && TryGetVisibleColumns(manager, out List<PropertyKey> directColumns, out _)
                    && directColumns.Exists(IsCommentProperty) == visible)
                    return true;

                // Compatibility fallback for views that don't reflect CM_STATE_VISIBLE
                // through SetColumnInfo. Keep this slower path transactional.
                if (!TryGetVisibleColumns(manager, out List<PropertyKey> visibleColumns, out error))
                    return false;

                bool listedVisible = visibleColumns.Exists(IsCommentProperty);
                if (listedVisible == visible) return true;
                if (!TryGetAllColumnStates(manager, out List<ColumnStateSnapshot> states, out error))
                    return false;

                int commentStateIndex = states.FindIndex(state => SameProperty(state.Key, CommentProperty));
                if (commentStateIndex < 0)
                    states.Add(new ColumnStateSnapshot(CommentProperty, info.State));
                else
                    states[commentStateIndex] = new ColumnStateSnapshot(CommentProperty, info.State);
                if (visible) visibleColumns.Add(CommentProperty);
                else visibleColumns.RemoveAll(IsCommentProperty);

                if (!TrySetColumns(manager, visibleColumns, out error))
                {
                    RestoreColumnLayout(manager, visibleColumns, states, wasVisible);
                    return false;
                }
                for (int i = 0; i < states.Count; i++)
                {
                    ColumnStateSnapshot snapshot = states[i];
                    uint desiredState = snapshot.State;
                    if (SameProperty(snapshot.Key, CommentProperty))
                        desiredState = visible ? desiredState | CmStateVisible : desiredState & ~CmStateVisible;
                    // SetColumns resets every state to zero; zero is already restored.
                    if (desiredState == 0) continue;
                    if (!TrySetColumnState(manager, snapshot.Key, desiredState, out error))
                    {
                        RestoreColumnLayout(manager, visibleColumns, states, wasVisible);
                        return false;
                    }
                }

                if (!TryGetVisibleColumns(manager, out List<PropertyKey> after, out error))
                {
                    RestoreColumnLayout(manager, visibleColumns, states, wasVisible);
                    return false;
                }
                bool isVisible = after.Exists(IsCommentProperty);
                if (isVisible != visible)
                {
                    error = "资源管理器未能应用“备注”列设置；请切换到详细信息视图后重试。";
                    RestoreColumnLayout(manager, visibleColumns, states, wasVisible);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "修改资源管理器备注列失败：" + ex.Message;
                return false;
            }
            finally
            {
                if (manager != null) ReleaseCom(manager);
                ReleaseCom(document);
            }
        }
        private static IColumnManagerNative QueryColumnManager(object document, object browser)
        {
            foreach (object candidate in new[] { document, browser })
            {
                if (candidate is not IServiceProviderNative provider) continue;
                IntPtr pointer = IntPtr.Zero;
                Guid service = FolderViewService;
                Guid iid = ColumnManagerIid;
                try
                {
                    int hr = provider.QueryService(ref service, ref iid, out pointer);
                    if (hr >= 0 && pointer != IntPtr.Zero)
                        return (IColumnManagerNative)Marshal.GetObjectForIUnknown(pointer);
                }
                finally
                {
                    if (pointer != IntPtr.Zero) Marshal.Release(pointer);
                }
            }
            return null;
        }

        private static bool TryGetAllColumnStates(IColumnManagerNative manager,
            out List<ColumnStateSnapshot> states, out string error)
        {
            states = new List<ColumnStateSnapshot>();
            error = string.Empty;
            int hr = manager.GetColumnCount(CmEnumAll, out uint count);
            if (hr < 0)
            {
                error = "读取资源管理器列状态失败（HRESULT 0x" + hr.ToString("X8") + "）。";
                return false;
            }
            if (count > MaxVisibleColumns)
            {
                error = "资源管理器返回了异常的列数量，已取消修改以保护现有布局。";
                return false;
            }
            if (count == 0) return true;

            int keySize = Marshal.SizeOf<PropertyKey>();
            IntPtr buffer = Marshal.AllocHGlobal(checked((int)count * keySize));
            try
            {
                hr = manager.GetColumns(CmEnumAll, buffer, count);
                if (hr < 0)
                {
                    error = "读取资源管理器列状态失败（HRESULT 0x" + hr.ToString("X8") + "）。";
                    return false;
                }
                for (int i = 0; i < count; i++)
                {
                    PropertyKey key = Marshal.PtrToStructure<PropertyKey>(IntPtr.Add(buffer, i * keySize));
                    var info = new CmColumnInfo
                    {
                        Size = (uint)Marshal.SizeOf<CmColumnInfo>(),
                        Mask = CmColumnInfoMaskAll,
                        Name = string.Empty
                    };
                    int infoHr = manager.GetColumnInfo(ref key, ref info);
                    if (infoHr < 0)
                    {
                        error = "无法读取资源管理器列“" + key.FormatId.ToString("D")
                            + ":" + key.PropertyId.ToString(CultureInfo.InvariantCulture)
                            + "”的状态（HRESULT 0x" + infoHr.ToString("X8") + "）；为保护原布局，已取消修改。";
                        return false;
                    }
                    states.Add(new ColumnStateSnapshot(key, info.State));
                }
                return true;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static bool TrySetColumnState(IColumnManagerNative manager, PropertyKey key,
            uint state, out string error)
        {
            var info = new CmColumnInfo
            {
                Size = (uint)Marshal.SizeOf<CmColumnInfo>(),
                Mask = CmMaskState,
                State = state,
                Name = string.Empty
            };
            int hr = manager.SetColumnInfo(ref key, ref info);
            if (hr >= 0)
            {
                error = string.Empty;
                return true;
            }
            error = "恢复资源管理器列状态失败（HRESULT 0x" + hr.ToString("X8") + "）。";
            return false;
        }

        private static void RestoreColumnLayout(IColumnManagerNative manager,
            List<PropertyKey> visibleColumns, List<ColumnStateSnapshot> states, bool commentVisible)
        {
            var originalVisible = new List<PropertyKey>(visibleColumns);
            if (commentVisible)
            {
                if (!originalVisible.Exists(IsCommentProperty)) originalVisible.Add(CommentProperty);
            }
            else originalVisible.RemoveAll(IsCommentProperty);
            TrySetColumns(manager, originalVisible, out _);
            foreach (ColumnStateSnapshot snapshot in states)
                TrySetColumnState(manager, snapshot.Key, snapshot.State, out _);
        }

        private static bool SameProperty(PropertyKey left, PropertyKey right) =>
            left.FormatId == right.FormatId && left.PropertyId == right.PropertyId;

        private static bool TryGetVisibleColumns(IColumnManagerNative manager,
            out List<PropertyKey> columns, out string error)
        {
            columns = new List<PropertyKey>();
            error = string.Empty;
            int hr = manager.GetColumnCount(CmEnumVisible, out uint count);
            if (hr < 0)
            {
                error = "读取资源管理器可见列失败（HRESULT 0x" + hr.ToString("X8") + "）。";
                return false;
            }
            if (count > MaxVisibleColumns)
            {
                error = "资源管理器返回了异常的列数量，已取消修改以保护现有布局。";
                return false;
            }
            if (count == 0) return true;

            int keySize = Marshal.SizeOf<PropertyKey>();
            IntPtr buffer = Marshal.AllocHGlobal(checked((int)count * keySize));
            try
            {
                hr = manager.GetColumns(CmEnumVisible, buffer, count);
                if (hr < 0)
                {
                    error = "读取资源管理器可见列失败（HRESULT 0x" + hr.ToString("X8") + "）。";
                    return false;
                }
                for (int i = 0; i < count; i++)
                    columns.Add(Marshal.PtrToStructure<PropertyKey>(IntPtr.Add(buffer, i * keySize)));
                return true;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static bool TrySetColumns(IColumnManagerNative manager, List<PropertyKey> columns,
            out string error)
        {
            error = string.Empty;
            int keySize = Marshal.SizeOf<PropertyKey>();
            IntPtr buffer = columns.Count == 0
                ? IntPtr.Zero
                : Marshal.AllocHGlobal(checked(columns.Count * keySize));
            try
            {
                for (int i = 0; i < columns.Count; i++)
                    Marshal.StructureToPtr(columns[i], IntPtr.Add(buffer, i * keySize), false);
                int hr = manager.SetColumns(buffer, (uint)columns.Count);
                if (hr >= 0) return true;
                error = "资源管理器拒绝了列布局修改（HRESULT 0x" + hr.ToString("X8") + "）。";
                return false;
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            }
        }

        private static bool IsCommentProperty(PropertyKey key) => SameProperty(key, CommentProperty);

        private static string ReadFolderPath(object browser)
        {
            object document = null, folder = null, self = null;
            try
            {
                document = GetProperty(browser, "Document");
                folder = GetProperty(document, "Folder");
                self = GetProperty(folder, "Self");
                return GetProperty(self, "Path") as string;
            }
            catch { return null; }
            finally
            {
                ReleaseCom(self);
                ReleaseCom(folder);
                ReleaseCom(document);
            }
        }

        private static object GetProperty(object target, string name) =>
            target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null);

        private static object Invoke(object target, string name, BindingFlags action, params object[] args) =>
            target.GetType().InvokeMember(name, action, null, target, args);

        private static bool PathsEqual(string left, string right)
        {
            try { return string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("文件夹路径为空。");
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full) ?? string.Empty;
            return full.Length > root.Length ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
        }

        private static void ReleaseCom(object value)
        {
            if (value == null || !Marshal.IsComObject(value)) return;
            try { Marshal.ReleaseComObject(value); } catch { }
        }
    }
}
