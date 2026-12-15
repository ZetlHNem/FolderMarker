using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace FolderMarker.WinUI3
{
    internal sealed partial class StackProbeApp
    {
        private async Task VerifyTrayMenuAppearance(MenuFlyout menu)
        {
            var rows = menu.Items.Where(i => i is MenuFlyoutItem or MenuFlyoutSubItem).ToArray();
            Check(rows.OfType<MenuFlyoutSubItem>().Any() && rows.OfType<MenuFlyoutItem>().Any() &&
                rows.All(i => VisualStateManager.GoToState(i, "NarrowPadding", false)),
                "tray exercises mouse padding for commands and submenus");
            await Task.Delay(100);
            Check(rows.All(i => i.ActualHeight >= 40 && i.MinHeight == 40 && double.IsNaN(i.Height)),
                "tray rows keep 40 DIP minimum without fixing text height");
            Check(menu.Items.OfType<MenuFlyoutSeparator>().All(i => i.ActualHeight > 0 && i.ActualHeight < 10),
                "tray separators keep native spacing");
            Check(rows.OfType<MenuFlyoutSubItem>().SelectMany(s => s.Items).OfType<MenuFlyoutItem>().All(i => i.MinHeight == 40),
                "folder commands use the same minimum height");
            DependencyObject element = menu.Items[0];
            while (element != null && element is not MenuFlyoutPresenter) element = VisualTreeHelper.GetParent(element);
            Check(element is MenuFlyoutPresenter presenter && (!DesktopAcrylicController.IsSupported() ||
                (menu.MenuFlyoutPresenterStyle != null && presenter.SystemBackdrop is DesktopAcrylicBackdrop)),
                "tray uses the native acrylic presenter when supported");
        }

        private async Task VerifyTrayMenuCommands()
        {
            var host = new TrayMenuWindow();
            var results = new List<int>();
            var field = typeof(TrayMenuWindow).GetField("_flyout", BindingFlags.Instance | BindingFlags.NonPublic);
            MenuFlyout CurrentMenu() => (MenuFlyout)field.GetValue(host);
            var folders = new List<string> { @"C:\Probe\alpha" };
            try
            {
                host.Open(folders, 120, 120, results.Add);
                await Task.Delay(200);
                var menu = CurrentMenu();
                host.Open(new List<string>(), 120, 120, _ => results.Add(-99));
                Check(menu.IsOpen && ReferenceEquals(menu, CurrentMenu()), "repeated tray click does not stack menus");
                await VerifyTrayMenuAppearance(menu);
                var item = menu.Items.OfType<MenuFlyoutItem>().Single(i => i.Text == "打开管理");
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(item) ?? new MenuFlyoutItemAutomationPeer(item);
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(300);
                Check(results.SequenceEqual(new[] { 1 }), "menu returns the selected command exactly once without dispatching it");
                host.Open(new List<string>(folders), 120, 120, results.Add);
                await Task.Delay(180);
                Check(menu.IsOpen && ReferenceEquals(menu, CurrentMenu()), "unchanged tray menu reuses controls and anchor");
                await VerifyTrayMenuAppearance(menu);
                host.Cancel();
                await Task.Delay(250);
                Check(results.SequenceEqual(new[] { 1, 0 }), "cancel never repeats the previous command");
                host.Open(new List<string> { @"C:\Probe\bravo" }, 120, 120, results.Add);
                await Task.Delay(180);
                var first = (MenuFlyoutSubItem)CurrentMenu().Items[0];
                Check(((MenuFlyoutItem)first.Items[0]).Text == "bravo", "same-length folder change replaces cached menu");
                host.Cancel();
                await Task.Delay(220);

                var work = Microsoft.UI.Windowing.DisplayArea.Primary.WorkArea;
                int anchorX = work.X + 120;
                int bottomY = work.Y + work.Height + 4;
                int topY = work.Y + 4;
                host.Open(new List<string>(folders), anchorX, bottomY, results.Add);
                await Task.Delay(180);
                var expandedMenu = CurrentMenu();
                var folderSubmenu = (MenuFlyoutSubItem)expandedMenu.Items[0];
                var submenuPeer = FrameworkElementAutomationPeer.CreatePeerForElement(folderSubmenu);
                ((IExpandCollapseProvider)submenuPeer.GetPattern(PatternInterface.ExpandCollapse)).Expand();
                await Task.Delay(120);
                host.Cancel();
                await Task.Delay(220);
                host.Open(new List<string>(folders), anchorX, bottomY, results.Add);
                await Task.Delay(180);
                Check(CurrentMenu().IsOpen && ReferenceEquals(expandedMenu, CurrentMenu()) &&
                    CurrentMenu().Placement == FlyoutPlacementMode.TopEdgeAlignedLeft,
                    "reopening after dismissing the expanded submenu retains stable upward placement");
                host.Cancel();
                await Task.Delay(220);

                host.ReleaseMenu();
                Check(CurrentMenu() == null && results.SequenceEqual(new[] { 1, 0, 0, 0, 0 }), "tray removal releases menu without dispatch");

                host.Open(folders, anchorX, topY, results.Add);
                await Task.Delay(180);
                Check(CurrentMenu().IsOpen && CurrentMenu().Placement == FlyoutPlacementMode.BottomEdgeAlignedLeft,
                    "tray near the top of the work area opens downward without placement fallback");
                host.Cancel();
                await Task.Delay(220);
                File.WriteAllLines(Path.Combine(Output, "tray-menu-events.txt"), results.Select(x => "Closed result=" + x));
            }
            finally { host.ReleaseMenu(); }
        }
    }
}
