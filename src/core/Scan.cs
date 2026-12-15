using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// 扫描/共享盘/watcher 层：扫根间隔与抖动、UNC 探测、文件系统事件泵、守护锁。
// 从 FolderMarker.cs 拆出来 —— 与 Watch.cs 的巡检逻辑配合，同属 partial class Program。

internal static partial class Program
{

    /// <summary>共享盘根扫描默认间隔（分钟）。守护进程 / 设置页 / 管理台共用这一个常量。</summary>
    public const int DefaultRootScanMinutes = 2;

    /// <summary>下次允许扫根的时间点（已含随机抖动，见 NextRootScanDelay）</summary>
    private static DateTime _nextRootScanAt = DateTime.MinValue;

    /// <summary>
    /// 扫根间隔自适应：小根按设置页的间隔（默认 2 分钟）；
    /// 大根（实测 8400 个目录要 11 秒）自动拉长到 30 分钟，别反复压 SMB。
    /// 以前每轮扫完都硬写成 5 分钟，会把设置页的值覆盖掉（已修）。
    /// </summary>
    private static TimeSpan _rootScanInterval = TimeSpan.FromMinutes(DefaultRootScanMinutes);
    private static int _rootScanSettingMinutes = -1;

    internal static int RootScanMinutes(int configured, TimeSpan elapsed)
    {
        int minutes = Math.Clamp(configured, 1, 120);
        return elapsed > TimeSpan.FromSeconds(2) ? Math.Max(30, minutes) : minutes;
    }

    // 保留守护状态诊断文件，仅显示与当前进程和这次设置匹配的实际间隔。
    private static void SaveRootInterval(int configured, int actual)
    {
        if (_rootScanSettingMinutes < 0) return;
        try { File.WriteAllText(Io(WatchPidPath() + ".scan"), $"{Environment.ProcessId},{configured},{actual}"); }
        catch (Exception ex) { TryLog(ex); }
    }

    internal static int EffectiveRootMinutes(int pid, int configured)
    {
        try
        {
            string path = Io(WatchPidPath() + ".scan");
            if (File.Exists(path))
            {
                string[] status = File.ReadAllText(path).Split(',');
                if (status.Length == 3 && status[0] == pid.ToString() && status[1] == configured.ToString()
                    && int.TryParse(status[2], out int minutes) && minutes is >= 1 and <= 120) return minutes;
            }
        }
        catch { }
        return configured;
    }

    private static readonly Random _scanRng = new Random();
    private static readonly object _scanRngLock = new object();

    /// <summary>
    /// 下一轮延迟 = 基础间隔 + 随机抖动（0~25%，最多 5 分钟）。
    /// 多台客户端不会再在同一秒齐刷刷扫共享盘；每轮重抽一次，长期完全错开。
    /// 开机强制 / 手动指定 root 不受抖动影响，仍然立即执行。
    /// </summary>
    private static TimeSpan NextRootScanDelay()
    {
        double maxMs = Math.Min(_rootScanInterval.TotalMilliseconds * 0.25, 5 * 60 * 1000);
        double jitterMs;
        lock (_scanRngLock) { jitterMs = _scanRng.NextDouble() * maxMs; }
        return _rootScanInterval + TimeSpan.FromMilliseconds(jitterMs);
    }

    private static DateTime _lastCacheSweep = DateTime.MinValue;

    /// <summary>是不是 UNC 网络路径（\\server\share\...）</summary>
    private static bool IsUncPath(string folder)
    {
        return !string.IsNullOrEmpty(folder) && folder.StartsWith(@"\\", StringComparison.Ordinal);
    }

    /// <summary>
    /// 是不是网络位置：UNC 路径，或「映射网络驱动器」盘符（Z:\...）。
    /// 关键：IsUncPath 只认 \\ 开头。用户把共享盘映射成 Z: 访问时它返回 false，
    /// 于是共享盘被当成普通本地盘，副本检测会把「另一台电脑用 UNC 标的文件夹」
    /// 误判成复制出来的副本而 clear 掉 —— 共享盘标记过段时间就没了。
    /// 凡是「共享盘不能当副本处理」的地方，都必须用这个函数而不是 IsUncPath。
    /// </summary>
    private static bool IsNetworkPath(string folder)
    {
        if (string.IsNullOrEmpty(folder)) { return false; }
        if (IsUncPath(folder)) { return true; }

        try
        {
            string full = Path.GetFullPath(Plain(folder));
            string root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) { return false; }
            DriveInfo di = new DriveInfo(root);
            // 不看 IsReady：共享盘临时断开时 IsReady 会变 false，
            // 这时候更要把它当网络盘保护起来（断线时读不到 ini，绝不能判副本/幽灵）。
            // DriveType 不需要盘符就绪就能取到，掉线时依然返回 Network。
            return di.DriveType == DriveType.Network;
        }
        catch { return false; }
    }

    /// <summary>取 \\server\share 这一段，用来判断整台共享盘是否可达</summary>
    private static string ShareRoot(string folder)
    {
        if (!IsUncPath(folder))
        {
            return null;
        }

        string rest = folder.Substring(2);
        int slash = rest.IndexOf('\\');
        if (slash <= 0)
        {
            return null;
        }

        int slash2 = rest.IndexOf('\\', slash + 1);
        string share = slash2 > 0 ? rest.Substring(0, slash2) : rest;
        return @"\\" + share;
    }

    /// <summary>
    /// 共享盘是否可达。用带超时的探测 —— 直接 Directory.Exists 在断网的 UNC 上
    /// 会卡到 TCP 超时（20 秒级），整轮巡检都被拖住。
    /// </summary>
    private static bool ShareReachable(string share)
    {
        try
        {
            System.Threading.Tasks.Task<bool> t =
                System.Threading.Tasks.Task.Factory.StartNew<bool>(
                    delegate { return Directory.Exists(share); });

            if (!t.Wait(1200))
            {
                return false;
            }

            return t.Result;
        }
        catch
        {
            return false;
        }
    }
    /// <summary>扫标记清单 + 配置过的共享盘根，把所有图标补齐/刷新</summary>
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
    /// <summary>上次颜色记录：DataDir\undo\&lt;hash&gt;.prev，内容是颜色 token</summary>
    private static string PrevColorPath(string folder)
    {
        return Path.Combine(Path.Combine(DataDir(), "undo"), PathHash(folder) + ".prev");
    }

    private static string ReadPrevColor(string folder)
    {
        try
        {
            string p = PrevColorPath(folder);
            if (!File.Exists(p)) { return null; }
            string t = File.ReadAllText(p, Encoding.UTF8).Trim().ToLowerInvariant();
            if (Array.IndexOf(ValidColors, t) >= 0 || IsCustomToken(t)) { return t; }
        }
        catch { }
        return null;
    }
    private static void WatcherOnFsEvent(object sender, FileSystemEventArgs e)
    {
        try
        {
            // 只关心用户的内容文件。我们自己的 desktop.ini 摘/还、.fm_tmp、
            // 签名侧车都会产生事件，不过滤的话会「自己写 → 自己重建 → 再写」打转。
            string name = Path.GetFileName(e.FullPath ?? "");
            if (name.Length == 0 ||
                name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".fm_tmp", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".fm_write_tmp", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".sig", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            FileSystemWatcher w = sender as FileSystemWatcher;
            if (w == null) return;
            lock (_watchLock)
            {
                // 旧监听器的最后一批事件可能晚于停止/重启到达。
                if (_watchers.TryGetValue(Plain(w.Path), out var active) && ReferenceEquals(active, w))
                    MarkPending(w.Path);
            }
        }
        catch { }
    }

    private static void WatcherOnFsError(object sender, System.IO.ErrorEventArgs e)
    {
        // 缓冲区溢出等错误：丢掉这个 watcher，下一轮巡检的 RebuildWatchers 会重建
        try
        {
            FileSystemWatcher w = sender as FileSystemWatcher;
            if (w == null) { return; }
            lock (_watchLock)
            {
                string key = null;
                foreach (KeyValuePair<string, FileSystemWatcher> kv in _watchers)
                {
                    if (ReferenceEquals(kv.Value, w)) { key = kv.Key; break; }
                }
                if (key != null) { _watchers.Remove(key); }
            }
            try { w.Dispose(); } catch { }
        }
        catch { }
    }

    private static void MarkPending(string folder)
    {
        lock (_pendingLock)
        {
            _pendingFolders[folder] = DateTime.UtcNow;
        }
    }

    /// <summary>去抖泵：事件停 500ms 后才真正重建，避免一次批量操作触发一串重建</summary>
    private static Thread _pump;
    private static ManualResetEvent _pumpStop;

    private static void StartWatchPump()
    {
        lock (_pendingLock)
        {
            if (_pump != null) return;
            _pumpStop = new ManualResetEvent(false);
            _pump = new Thread(WatchPumpLoop) { IsBackground = true, Name = "FolderMarker.FileEvents" };
            try { _pump.Start(); }
            catch
            {
                _pump = null;
                _pumpStop.Dispose();
                _pumpStop = null;
                throw;
            }
        }
    }

    private static void StopWatchPump()
    {
        _pumpStop?.Set();
        lock (_watchLock)
        {
            foreach (var watcher in _watchers.Values)
                try { watcher.Dispose(); } catch { }
            _watchers.Clear();
        }
        // 只在巡检工作线程等待当前文件写入完成，绝不在 UI 线程 Join。
        _pump?.Join();
        lock (_pendingLock)
        {
            _pendingFolders.Clear();
            _pumpStop?.Dispose();
            _pumpStop = null;
            _pump = null;
        }
    }

    private static void WatchPumpLoop()
    {
        while (!_pumpStop.WaitOne(300))
        {
            List<string> due = null;
            lock (_pendingLock)
            {
                DateTime now = DateTime.UtcNow;
                foreach (KeyValuePair<string, DateTime> kv in _pendingFolders)
                {
                    if ((now - kv.Value).TotalMilliseconds >= 500)
                    {
                        if (due == null) { due = new List<string>(); }
                        due.Add(kv.Key);
                    }
                }
                if (due != null)
                {
                    foreach (string f in due) { _pendingFolders.Remove(f); }
                }
            }

            if (due == null) { continue; }

            foreach (string f in due)
            {
                if (_pumpStop.WaitOne(0)) return;
                // 单条事件泵顺序处理；RefreshOne 自身使用每个目录的 PathLock 与巡检互斥。
                try { RefreshOne(f, false); }
                catch (Exception ex) { TryLog(ex); }
            }
        }
    }

    /// <summary>只供诊断；守护线程与管理窗口共用 PID。</summary>
    private static string WatchPidPath()
    {
        return Path.Combine(DataDirPath(), "watch.pid");
    }

}
