using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace FolderMarker.WinUI3
{
    internal sealed partial class StackProbeApp
    {
        private async Task VerifyTrayMenuCommands()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var type = typeof(TrayMenuWindow);
            var result = type.GetField("_result", flags);
            result.SetValue(null, 0);
            var menu = (MenuFlyout)type.GetMethod("Build", flags).Invoke(null, null);
            var anchor = new Button { Content = "Tray menu probe" };
            var window = new Window { Content = anchor };
            var trace = new List<string>();
            int closedResult = -99;
            var item = menu.Items.OfType<MenuFlyoutItem>().Single(i => i.Text == "打开管理");
            menu.Closed += (s, e) => { closedResult = (int)result.GetValue(null); trace.Add("Closed result=" + closedResult); };
            item.Click += (s, e) => trace.Add("Click result=" + result.GetValue(null));
            try
            {
                window.Activate();
                await Task.Delay(120);
                menu.ShowAt(anchor);
                await Task.Delay(120);
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(item) ?? new MenuFlyoutItemAutomationPeer(item);
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(160);
                File.WriteAllLines(Path.Combine(Output, "tray-menu-events.txt"), trace);
                Check((int)result.GetValue(null) == 1, "real tray menu item click records the open command without dispatching it");
                Check(closedResult == 1, "tray menu close sees the selected command instead of cancellation");
            }
            finally
            {
                menu.Hide();
                window.Close();
            }
        }
    }
}
