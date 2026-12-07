using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FolderMarker.WinUI3
{
    internal sealed partial class StackProbeApp
    {
        internal static bool SetupCompletion;
        internal static string SetupCompletionCase = "checked";

        private async Task VerifySetupCompletion()
        {
            // Only create the real UI. Invoke Primary_Click only AFTER completion;
            // inject the launch boundary so no installed app or installation is run.
            // The probe runs outside _setup, so Closed schedules no directory deletion.
            try
            {
                int launches = 0;
                var setup = new SetupWindow(null, () =>
                {
                    launches++;
                    if (SetupCompletionCase == "launch-failed")
                        throw new InvalidOperationException("隔离启动错误");
                });
                bool closed = false;
                setup.Closed += (s, e) => closed = true;
                setup.Activate();
                await Task.Delay(150);
                var root = (Grid)setup.Content;
                var launch = (CheckBox)root.FindName("LaunchAfterInstallCheck");
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(SetupWindow).GetField("_working", flags).SetValue(setup, true);
                typeof(SetupWindow).GetMethod("ShowProgress", flags).Invoke(setup, new object[] { "正在安装…", "验证", "", 99d });
                typeof(SetupWindow).GetMethod("ShowError", flags).Invoke(setup, new object[] { "隔离测试错误" });
                await Task.Delay(100);
                Check(!closed && ((TextBlock)root.FindName("DoneText")).Text == "隔离测试错误"
                    && ((Grid)root.FindName("DonePanel")).Visibility == Visibility.Visible,
                    "installation errors keep the real setup window open with details");
                Check(((Button)root.FindName("PrimaryBtn")).IsEnabled
                    && (string)((Button)root.FindName("PrimaryBtn")).Content == "关闭",
                    "failed installation retains an enabled close button");
                Check(launch.Visibility == Visibility.Collapsed && launches == 0,
                    "failed installation hides the launch option and never launches");
                if (SetupCompletionCase == "failed")
                {
                    // Even a stale checked state must not launch after failure.
                    launch.IsChecked = true;
                    typeof(SetupWindow).GetMethod("Primary_Click", flags).Invoke(setup,
                        new object[] { root.FindName("PrimaryBtn"), new RoutedEventArgs() });
                    Check(closed && launches == 0, "Close after failure exits without launching");
                    File.WriteAllText(Path.Combine(Output, "result.txt"), "PASS " + _passed + " real setup failure checks\n");
                    return;
                }
                typeof(SetupWindow).GetField("_working", flags).SetValue(setup, true);
                var ring = (ProgressRing)root.FindName("Ring");
                ring.IsActive = true;
                typeof(SetupWindow).GetMethod("ShowDone", flags).Invoke(setup, null);
                await Task.Delay(150);
                Check(!closed && ((Grid)root.FindName("DonePanel")).Visibility == Visibility.Visible
                    && ((TextBlock)root.FindName("DoneTitle")).Text == "安装完成",
                    "successful installation keeps the completion page open");
                Check(!ring.IsActive
                    && !(bool)typeof(SetupWindow).GetField("_working", flags).GetValue(setup),
                    "completion stops progress animation and late progress updates");
                var complete = (Button)root.FindName("PrimaryBtn");
                Check(complete.IsEnabled && (string)complete.Content == "完成"
                    && ((Button)root.FindName("CancelBtn")).Visibility == Visibility.Collapsed
                    && root.FindName("SecondaryBtn") == null,
                    "success offers Finish with no separate launch button");
                Check(launch.Visibility == Visibility.Visible && launch.IsChecked == true,
                    "successful installation offers a checked launch option by default");
                Check(launches == 0, "completion page does not launch before Finish");
                if (SetupCompletionCase == "checked")
                    await Capture(root, "setup-completion.png", crop: false);
                if (SetupCompletionCase == "unchecked") launch.IsChecked = false;
                typeof(SetupWindow).GetMethod("Primary_Click", flags).Invoke(setup, new object[] { complete, new RoutedEventArgs() });
                if (SetupCompletionCase == "launch-failed")
                {
                    Check(!closed && launches == 1 && complete.IsEnabled
                        && launch.IsChecked == false
                        && ((TextBlock)root.FindName("DoneTitle")).Text == "安装完成"
                        && ((TextBlock)root.FindName("DoneText")).Text.Contains("隔离启动错误"),
                        "launch failure keeps installation successful and shows a recoverable error");
                    typeof(SetupWindow).GetMethod("Primary_Click", flags).Invoke(setup,
                        new object[] { complete, new RoutedEventArgs() });
                    Check(closed && launches == 1, "Finish after launch failure closes without relaunching");
                }
                else
                {
                    Check(closed, "Finish closes the completed installer without running installation again");
                    Check(launches == (SetupCompletionCase == "checked" ? 1 : 0),
                        "Finish launches exactly once when checked and never when unchecked");
                }
                File.WriteAllText(Path.Combine(Output, "result.txt"), "PASS " + _passed + " real setup completion checks\n");
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Output, "result.txt"), "FAIL " + ex);
                Environment.ExitCode = 1;
            }
            finally { Exit(); }
        }
    }
}
