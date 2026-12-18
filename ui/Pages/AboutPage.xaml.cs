using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3.Pages
{
    public sealed partial class AboutPage : Page
    {
        public AboutPage()
        {
            this.InitializeComponent();
            Reload();
        }

        private void Reload()
        {
            VerText.Text = "版本 " + EngineVersion();
            BuildText.Text = "界面构建 " + BuildDate();
            MarkedCount.Text = Engine.TryReadMarked(out var marks) ? marks.Count.ToString() : "读取失败";
            RootsCount.Text = Engine.TryReadRoots(out var roots) ? roots.Count.ToString() : "读取失败";

            string appDir = AppContext.BaseDirectory.TrimEnd('\\');
            AppPath.Text = appDir;
            DataPath.Text = Engine.AppDir;
            ToolTipService.SetToolTip(AppPath, appDir);
            ToolTipService.SetToolTip(DataPath, Engine.AppDir);

            int cacheFiles = 0;
            long cacheBytes = 0;
            try
            {
                if (Directory.Exists(Engine.CacheDir))
                {
                    foreach (var f in Directory.GetFiles(Engine.CacheDir, "*", SearchOption.AllDirectories))
                    {
                        cacheFiles++;
                        try { cacheBytes += new FileInfo(f).Length; } catch { }
                    }
                }
            }
            catch { }

            CacheValue.Text = cacheFiles.ToString();
            CacheLabel.Text = "图标缓存 · " + (cacheBytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
        }

        private static string EngineVersion()
        {
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(Engine.EngineExe);
                return vi.FileVersion ?? vi.ProductVersion ?? "未知";
            }
            catch { return "未知"; }
        }

        private static string BuildDate()
        {
            try { return File.GetLastWriteTime(Engine.EngineExe).ToString("yyyy-MM-dd"); }
            catch { return "—"; }
        }

        private void OpenData_Click(object sender, RoutedEventArgs e) => OpenPath(Engine.AppDir);

        private void OpenAppDir_Click(object sender, RoutedEventArgs e)
            => OpenPath(AppContext.BaseDirectory.TrimEnd('\\'));

        private void OpenErrorLog_Click(object sender, RoutedEventArgs e)
        {
            string p = Path.Combine(Engine.AppDir, "error.log");
            if (!File.Exists(p))
            {
                _ = ShowDialog("没有错误日志", "error.log 不存在，说明没有记录到异常。");
                return;
            }
            try { Process.Start("notepad.exe", "\"" + p + "\""); }
            catch (Exception ex) { _ = ShowDialog("打开失败", ex.Message); }
        }

        private async void Rebuild_Click(object sender, RoutedEventArgs e)
        {
            var confirm = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = "重建图标缓存",
                Content = "把所有已标记文件夹的图标按当前内容重画一遍。文件夹多的时候可能要几分钟，期间资源管理器里的图标会陆续刷新。",
                PrimaryButtonText = "开始重建",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };
            if (await Dialogs.ShowAsync(confirm) != ContentDialogResult.Primary) return;

            RebuildBtn.IsEnabled = false;
            bool ok = await Task.Run(Engine.RebuildIcons);
            RebuildBtn.IsEnabled = true;
            Reload();
            await ShowDialog(ok ? "已重建图标缓存" : "重建失败",
                ok ? "全部标记已按当前内容重画。" : "有标记未能刷新。请检查共享盘连接和文件占用，稍后重试。详情见「日志」页的 refresh.log。");
        }

        private static void OpenPath(string path)
        {
            try { Process.Start("explorer.exe", "\"" + path + "\""); } catch { }
        }

        private async Task ShowDialog(string title, string content)
        {
            var dlg = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = title,
                Content = content,
                CloseButtonText = "知道了"
            };
            await Dialogs.ShowAsync(dlg);
        }
    }
}
