#if FM_WINUI3
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// ContentDialog 串行化：同一个 XamlRoot 一次只允许一个对话框，
    /// 第二个 ShowAsync 会直接抛异常（async void 里没人接 = 未捕获异常 + 对话框不弹）。
    /// 所有弹窗一律走这里：排队显示，并把异常收成「取消」。
    /// </summary>
    internal static class Dialogs
    {
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
        {
            if (dialog == null) return ContentDialogResult.None;
            // 独立弹层不继承窗口 RootGrid，显式给一个（调用方已指定则尊重）
            try
            {
                if (dialog.RequestedTheme == ElementTheme.Default)
                    dialog.RequestedTheme = AppTheme.Current;
            }
            catch { }
            await Gate.WaitAsync();
            try
            {
                return await dialog.ShowAsync();
            }
            catch
            {
                // 窗口已关 / XamlRoot 失效 / 并发弹窗：按取消处理，不让异常冲进 async void
                return ContentDialogResult.None;
            }
            finally
            {
                try { Gate.Release(); } catch { }
            }
        }
    }
}
#endif
