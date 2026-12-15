using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

// 在线更新：从 GitHub Releases 检查新版本、下载安装包、静默安装。
// 全部网络操作都包在 try 里，失败绝不抛到主程序（更新是增强功能，不能拖垮标记）。
internal static partial class Program
{
    private sealed class UpdateWebClient : WebClient
    {
        protected override WebRequest GetWebRequest(Uri address)
        {
            WebRequest request = base.GetWebRequest(address);
            request.Timeout = 20000;
            if (request is HttpWebRequest http) { http.ReadWriteTimeout = 20000; }
            return request;
        }
    }
    private const string UpdateRepo = "ZetlHNem/FolderMarker";
    private const string LatestApi = "https://api.github.com/repos/" + UpdateRepo + "/releases/latest";
    private const string LatestPage = "https://github.com/" + UpdateRepo + "/releases/latest";

    /// <summary>GitHub 上最新版本的检查结果</summary>
    internal sealed class UpdateInfo
    {
        public string Version;       // "v2.3.9"
        public string DownloadUrl;   // 安装包直链
        public string Error;         // 失败原因（成功为 null）
        public bool Ok { get { return Error == null && Version != null; } }
    }

    /// <summary>
    /// 拿最新版本号 + 安装包直链。
    /// 主通道走 github.com 的 /releases/latest —— 它返回 302，Location 里带 tag，
    /// 不算 API 额度、几乎不会被限流（api.github.com 匿名额度很容易被耗尽，实测会 403）。
    /// 备用通道才用 api.github.com 解析 JSON。
    /// 安装包链接按本项目固定命名拼：releases/download/&lt;tag&gt;/FolderMarker-setup-&lt;tag&gt;.exe。
    /// </summary>
    private static UpdateInfo CheckLatestVersion()
    {
        UpdateInfo info = new UpdateInfo();
        try
        {
            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

            // 主通道：github.com 302 重定向，免额度
            string tag = TagFromRedirect(LatestPage);
            if (!string.IsNullOrEmpty(tag))
            {
                info.Version = tag;
                info.DownloadUrl = SetupUrlFor(tag);
                return info;
            }

            // 备用通道：api.github.com JSON（可能被限流）
            using (WebClient wc = new UpdateWebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers.Add("User-Agent", "FolderMarker-Updater");
                wc.Headers.Add("Accept", "application/vnd.github+json");
                string json = wc.DownloadString(LatestApi);
                if (string.IsNullOrEmpty(json) || json.IndexOf("\"tag_name\"", StringComparison.Ordinal) < 0)
                {
                    info.Error = "无法连接 GitHub 检查更新，请检查网络后重试";
                    return info;
                }
                info.Version = ExtractJsonString(json, "tag_name");
                info.DownloadUrl = ExtractExeAssetUrl(json);
                if (string.IsNullOrEmpty(info.Version) || string.IsNullOrEmpty(info.DownloadUrl))
                {
                    info.Error = "返回内容里没找到版本号或安装包";
                }
            }
        }
        catch (Exception ex)
        {
            info.Error = ShortNetError(ex);
        }
        return info;
    }

    /// <summary>
    /// 请求 github.com/.../releases/latest，用 AllowAutoRedirect=false 接 302，
    /// 从 Location 头里抠出 /tag/vX.Y.Z。不消耗 API 额度。
    /// </summary>
    private static string TagFromRedirect(string url)
    {
        try
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.AllowAutoRedirect = false;
            req.UserAgent = "FolderMarker-Updater";
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            string location = null;
            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    location = resp.Headers["Location"];
                }
            }
            catch (WebException we)
            {
                // 302 在 .NET 里当异常处理（关了自动重定向时），从响应头拿 Location
                using HttpWebResponse resp = we.Response as HttpWebResponse;
                if (resp != null) { location = resp.Headers["Location"]; }
            }
            return TagFromLocation(location);
        }
        catch { return null; }
    }

    /// <summary>从 302 的 Location 里抠出 vX.Y.Z（纯函数，便于自检离线验证）</summary>
    private static string TagFromLocation(string location)
    {
        if (string.IsNullOrEmpty(location)) { return null; }
        Match m = Regex.Match(location, @"/releases/tag/(v\d+\.\d+\.\d+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>按固定命名拼安装包直链</summary>
    private static string SetupUrlFor(string tag)
    {
        if (string.IsNullOrEmpty(tag)) { return null; }
        return string.Format("https://github.com/{0}/releases/download/{1}/FolderMarker-setup-{1}.exe",
            UpdateRepo, tag);
    }

    /// <summary>apk 版本号是否有更新：v2.3.9 比 2.3.8 新则为 true</summary>
    private static bool IsNewerVersion(string latest, string current)
    {
        int[] a = ParseVersion(latest);
        int[] b = ParseVersion(current);
        for (int i = 0; i < 3; i++)
        {
            if (a[i] > b[i]) { return true; }
            if (a[i] < b[i]) { return false; }
        }
        return false;
    }

    private static int[] ParseVersion(string s)
    {
        int[] v = new int[] { 0, 0, 0 };
        if (string.IsNullOrEmpty(s)) { return v; }
        Match m = Regex.Match(s, @"(\d+)\.(\d+)\.(\d+)");
        if (!m.Success) { return v; }
        int.TryParse(m.Groups[1].Value, out v[0]);
        int.TryParse(m.Groups[2].Value, out v[1]);
        int.TryParse(m.Groups[3].Value, out v[2]);
        return v;
    }

    /// <summary>
    /// 下载安装包到临时目录并静默安装。返回 null 表示成功，否则是错误说明。
    /// 下载完先校验是 PE 文件（MZ 头）再执行，避免把错误页当安装包跑。
    /// progress(percent, status) 可选：UI 用来显示实时进度，null 表示不报进度。
    /// </summary>
    private static string DownloadAndInstall(UpdateInfo info, Action<int, string> progress, int keepPid = 0)
    {
        string temp = null;
        try
        {
            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

            temp = Path.Combine(Path.GetTempPath(),
                "FolderMarker-setup-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");

            if (progress != null) { progress(0, "正在连接 GitHub…"); }

            // 用异步下载 + 事件拿进度；ManualResetEvent 把异步等成同步，保持调用方契约不变
            using (WebClient wc = new UpdateWebClient())
            using (System.Threading.ManualResetEvent done = new System.Threading.ManualResetEvent(false))
            {
                Exception downloadError = null;
                wc.Headers.Add("User-Agent", "FolderMarker-Updater");
                wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e)
                {
                    if (progress != null)
                    {
                        progress(Math.Min(99, e.ProgressPercentage),
                            string.Format("正在下载 {0}%  ({1:N1} / {2:N1} MB)",
                                e.ProgressPercentage,
                                e.BytesReceived / 1048576.0,
                                e.TotalBytesToReceive > 0 ? e.TotalBytesToReceive / 1048576.0 : 0.0));
                    }
                };
                System.ComponentModel.AsyncCompletedEventHandler completed = delegate(object s, System.ComponentModel.AsyncCompletedEventArgs e)
                {
                    downloadError = e.Cancelled ? new OperationCanceledException("下载已取消") : e.Error;
                    // A cancellation callback may arrive after the bounded wait disposes done.
                    try { done.Set(); } catch (ObjectDisposedException) { }
                };
                wc.DownloadFileCompleted += completed;
                try
                {
                    wc.DownloadFileAsync(new Uri(info.DownloadUrl), temp);
                    if (!done.WaitOne(TimeSpan.FromMinutes(10)))
                    {
                        wc.CancelAsync();
                        return "下载超时（10 分钟），请检查网络后重试";
                    }
                }
                finally { wc.DownloadFileCompleted -= completed; }
                if (downloadError != null) { throw downloadError; }
            }

            // 基本校验：必须是可执行文件且带 MZ 头，大小合理（>1MB）
            FileInfo fi = new FileInfo(temp);
            if (!fi.Exists || fi.Length < 1024 * 1024) { return "下载文件过小，可能下载失败"; }
            using (FileStream fs = new FileStream(temp, FileMode.Open, FileAccess.Read))
            {
                byte[] head = new byte[2];
                if (fs.Read(head, 0, 2) < 2 || head[0] != (byte)'M' || head[1] != (byte)'Z')
                { return "下载的不是有效的安装程序"; }
            }

            Diag("正在退出程序并启动安装器…");
            ProcessStartInfo psi = new ProcessStartInfo(temp);
            psi.Arguments = "/VERYSILENT /NORESTART /MERGETASKS=!desktopicon";
            psi.UseShellExecute = true;
            Process installer = Process.Start(psi);
            if (installer == null) { return "无法启动安装程序"; }
            progress?.Invoke(100, "已启动安装程序");

            // 安装器已启动，此时结束其它 FolderMarker 进程（托盘/守护/旧安装向导），
            // 释放 _setup / 程序目录里 DLL 的文件锁。
            // 必须先启动再结束：反了没人拉起安装器。
            // 不结束会导致安装器弹「DeleteFile 失败；错误代码 5。拒绝访问」让用户手动重试。
            // keepPid 是发起更新的管理窗口：必须留着它显示进度，等它自己收尾退出。
            KillOtherInstances(keepPid);
            return null;
        }
        catch (Exception ex)
        {
            string err = ShortNetError(ex);
            // 下载/启动阶段的异常也要落日志：界面只在失败时读 update.log 尾部，
            // 不写就只剩版本信息，看不出失败原因。
            Diag("下载异常: " + ex.GetType().Name + " — " + err);
            return err;
        }
        finally
        {
            // 安装包是自己启动的，Windows 会在进程退出后释放文件；
            // 这里不立即删（可能还在安装中），交给下次启动清理旧临时包。
            CleanOldUpdateTemp();
        }
    }

    /// <summary>清理上次残留的更新包（启动/更新时调用）</summary>
    private static void CleanOldUpdateTemp()
    {
        try
        {
            foreach (string f in Directory.GetFiles(Path.GetTempPath(), "FolderMarker-setup-*.exe"))
            {
                try { File.Delete(f); } catch { }
            }
        }
        catch { }
    }

    // ---- JSON 极简解析（不引 Newtonsoft，够用即可）----

    private static string ExtractJsonString(string json, string key)
    {
        if (string.IsNullOrEmpty(json)) { return null; }
        string pat = "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"";
        Match m = Regex.Match(json, pat);
        if (!m.Success) { return null; }
        return m.Groups[1].Value.Replace("\\/", "/").Replace("\\\"", "\"");
    }

    /// <summary>从 releases/latest 的 assets 数组里找 .exe 安装包的 browser_download_url</summary>
    private static string ExtractExeAssetUrl(string json)
    {
        if (string.IsNullOrEmpty(json)) { return null; }
        // 不能用 \{[^{}]*\} 匹配 asset 对象 —— GitHub 真实返回里每个 asset 内嵌了
        // uploader:{...}，含嵌套大括号，那个正则一个都匹配不到（曾导致「检查失败：
        // 返回内容里没找到版本号或安装包」）。改为直接抓所有 browser_download_url，
        // 挑第一个 .exe 结尾的；zip/tar.gz 等源码包的 url 不会以 .exe 结尾，自然被跳过。
        string pat = "\"browser_download_url\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"";
        foreach (Match m in Regex.Matches(json, pat))
        {
            string url = m.Groups[1].Value.Replace("\\/", "/").Replace("\\\"", "\"");
            if (url.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { return url; }
        }
        return null;
    }

    private static string ShortNetError(Exception ex)
    {
        if (ex is WebException)
        {
            WebException we = (WebException)ex;
            if (we.Status == WebExceptionStatus.Timeout) { return "连接超时"; }
            if (we.Status == WebExceptionStatus.ProtocolError && we.Response != null)
            {
                HttpWebResponse resp = we.Response as HttpWebResponse;
                if (resp != null && (int)resp.StatusCode == 403)
                { return "GitHub 暂时拒绝了检查请求（请稍后再试）"; }
                if (resp != null && (int)resp.StatusCode == 404)
                { return "找不到更新信息"; }
            }
            return "网络错误：" + we.Status;
        }
        return ex.Message;
    }

    // UpdateUiState 已在后台线程执行检查；只有用户确认后的安装才需要独立进程。
    internal static bool CheckUpdateForUi() => CmdUpdate(new[] { "update" }) == 0;

    /// <summary>命令行：update 检查版本，update install 直接下载安装</summary>
    private static int CmdUpdate(string[] args)
    {
        // 每次调用从干净日志开始：界面用 ReadLogTail 展示本次结果，
        // 不清空会把上一次检查的记录一起显示出来（看起来像重复检查）。
        ResetLog();

        UpdateInfo info = CheckLatestVersion();
        if (!info.Ok)
        {
            Diag("检查更新失败: " + info.Error);
            return 1;
        }
        bool newer = IsNewerVersion(info.Version, AppVersion);
        Diag("当前版本: " + AppVersion);
        Diag("最新版本: " + info.Version + (newer ? "（有更新）" : "（已是最新）"));
        Diag("下载: " + info.DownloadUrl);
        if (args.Length > 1 && args[1].Equals("install", StringComparison.OrdinalIgnoreCase))
        {
            if (!newer) { Diag("未启动安装程序：当前没有可用更新。"); return 3; }
            Diag("开始下载安装包…");
            // UI 通过环境变量告诉下载子进程「这个 PID 别杀」——它是发起更新的窗口，
            // 要留着把进度渲染出来，收尾时自己退出。
            int keepPid = 0;
            string keepEnv = Environment.GetEnvironmentVariable("FM_UPDATE_UI_PID");
            if (!string.IsNullOrEmpty(keepEnv)) { int.TryParse(keepEnv, out keepPid); }

            // 进度写日志：安装器是跨进程调用，UI 只能靠轮询 update.log 拿进度。
            // 同一百分比只写一次，避免日志被刷屏。
            int lastPct = -1;
            string err = DownloadAndInstall(info, (pct, text) =>
            {
                if (pct == lastPct) { return; }
                lastPct = pct;
                Diag("进度: " + pct + "% " + text);
            }, keepPid);
            if (err != null) { Diag("安装失败: " + err); return 2; }
            Diag("已开始安装 " + info.Version);
        }
        return 0;
    }

    /// <summary>清空 update.log，让本次调用独占日志</summary>
    private static void ResetLog()
    {
        try
        {
            string p = Path.Combine(DataDir(), "update.log");
            if (File.Exists(p)) { File.Delete(p); }
        }
        catch { }
    }

    /// <summary>
    /// 结束**其它** FolderMarker 进程（托盘、守护、残留的安装向导），释放文件锁。
    /// 新旧程序名都要覆盖：旧版本可能还叫 FolderMarker3。
    ///
    /// 不结束本进程：本进程可能正跑着管理台界面，强杀会让「下载中…」的状态
    /// 永远收不回来（用户看到的就是按钮和进度条一直不刷新，然后窗口突然消失）。
    /// 何时退出由调用方决定 —— 界面先刷新完控件，再 Application.Current.Exit()。
    /// </summary>
    private static void KillOtherInstances(int keepPid)
    {
        int self = Environment.ProcessId;
        foreach (string name in new[] { "FolderMarker", "FolderMarker3" })
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); }
            catch { continue; }
            foreach (Process p in procs)
            {
                try
                {
                    // 本进程（下载子进程）和发起更新的 UI 进程都要留着：
                    // UI 要把「下载完成 / 正在退出」渲染出来再自己退出。
                    if (p.Id == self || p.Id == keepPid) { continue; }
                    p.Kill();
                    p.WaitForExit(3000);
                }
                catch { }
            }
        }
    }

    /// <summary>给命令行用的简单输出（写诊断文件 + 控制台）</summary>
    private static void Diag(string line)
    {
        try { Console.WriteLine(line); } catch { }
        try
        {
            string p = Path.Combine(DataDirPath(), "update.log");
            File.AppendAllText(Io(p), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + "\r\n",
                new UTF8Encoding(false));
        }
        catch { }
    }
}
