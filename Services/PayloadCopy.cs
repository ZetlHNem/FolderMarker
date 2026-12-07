using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace FolderMarker.WinUI3.Services
{
    // File-only transaction: never touch registration until the payload is complete.
    internal static class PayloadCopy
    {
        internal static void Copy(IReadOnlyList<(string Source, string Target)> files,
            CancellationToken ct, Action<int, long> progress = null)
        {
            string backupDir = Path.Combine(Path.GetTempPath(), "FM-InstallBackup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(backupDir);
            var changed = new List<(string Target, string Backup)>();
            bool keepBackup = false;
            long bytes = 0;
            try
            {
                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    string target = Path.GetFullPath(file.Target);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    string staging = target + "." + Guid.NewGuid().ToString("N") + ".fm_install_tmp";
                    try
                    {
                        File.Copy(file.Source, staging, false);
                        string backup = null;
                        if (File.Exists(target))
                        {
                            backup = Path.Combine(backupDir, changed.Count.ToString());
                            File.Copy(target, backup, false);
                        }
                        // Record before replacing so even a failed commit is rolled back.
                        changed.Add((target, backup));
                        File.Move(staging, target, true);
                        bytes += new FileInfo(file.Source).Length;
                        progress?.Invoke(changed.Count, bytes);
                    }
                    finally { if (File.Exists(staging)) File.Delete(staging); }
                }
                ct.ThrowIfCancellationRequested();
            }
            catch (Exception failure)
            {
                var errors = new List<Exception> { failure };
                for (int i = changed.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        var file = changed[i];
                        if (file.Backup != null) File.Copy(file.Backup, file.Target, true);
                        else File.Delete(file.Target);
                    }
                    catch (Exception ex) { errors.Add(ex); keepBackup = true; }
                }
                if (keepBackup)
                    throw new AggregateException("复制失败，部分文件无法回滚。原文件备份保留在：" + backupDir, errors);
                throw new IOException("安装复制失败，已回滚程序和图标文件：" + failure.Message, failure);
            }
            finally
            {
                if (!keepBackup) { try { Directory.Delete(backupDir, true); } catch { } }
            }
        }
    }
}
