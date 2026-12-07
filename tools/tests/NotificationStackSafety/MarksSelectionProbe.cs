using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FolderMarker.WinUI3.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;

namespace FolderMarker.WinUI3
{
    internal sealed partial class StackProbeApp
    {
        private async Task VerifyMarksSelection()
        {
            // Real page and controls, but synthetic rows: never mark or open a user folder.
            var page = new MarksPage();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            ((DispatcherTimer)typeof(MarksPage).GetField("_timer", flags).GetValue(page)).Stop();
            var all = (List<FolderItem>)typeof(MarksPage).GetField("_all", flags).GetValue(page);
            all.Clear();
            foreach (string name in new[] { "Alpha", "Beta", "Gamma" })
                all.Add(new FolderItem
                {
                    Path = @"C:\FM-Selection-Probe\" + name, Name = name,
                    ColorTitle = "红色", CacheText = "正常", DirText = "正常",
                    DotBrush = new SolidColorBrush(Microsoft.UI.Colors.Red)
                });
            var applyFilter = typeof(MarksPage).GetMethod("ApplyFilter", flags);
            applyFilter.Invoke(page, null);
            var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load(
                "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Background=\"{ThemeResource SolidBackgroundFillColorBaseBrush}\" />");
            surface.RequestedTheme = ElementTheme.Light;
            surface.Children.Add(page);
            var window = new Window { Title = "FolderMarker independent preview and batch selection verification", Content = surface };
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1120, 780));
            window.Activate();
            try
            {
                await Task.Delay(250);
                var list = (ListView)page.FindName("MarkList");
                list.UpdateLayout();
                ListViewItem Row(int index) => (ListViewItem)list.ContainerFromItem(all[index]);
                CheckBox Box(int index) => Find<CheckBox>(Row(index));
                TextBlock Name(int index) => Descendants(Row(index)).OfType<TextBlock>().First(text => text.Text == all[index].Name);
                List<FolderItem> Selected() => (List<FolderItem>)typeof(MarksPage).GetMethod("SelectedTargets", flags).Invoke(page, null);
                var title = (TextBlock)page.FindName("DetailTitle");
                var panel = (Border)page.FindName("DetailPanel");
                bool PreviewIs(int index) => list.SelectedItem == all[index] && Row(index)?.IsSelected == true && title.Text == all[index].Path;
                bool NoPreview() => list.SelectedItem == null && title.Text == ""
                    && !(bool)typeof(MarksPage).GetField("_detailOpen", flags).GetValue(page);
                async Task Preview(int index)
                {
                    // WinUI's realized container peer does not expose SelectionItem.
                    // Set native selection to exercise the real SelectionChanged path.
                    list.SelectedItem = all[index];
                    await Task.Delay(80);
                }
                Check(list.SelectionMode == ListViewSelectionMode.Single && !list.IsItemClickEnabled && Box(0) != null,
                    "marks list exposes single-row preview selection alongside explicit batch checkboxes");

                Check(Selected().Count == 0 && Box(0).IsChecked == false && NoPreview(),
                    "rendering row content does not automatically preview or check a folder");
                await ToggleMarksBox(Box(0));
                Check(Selected().SequenceEqual(new[] { all[0] }) && NoPreview(),
                    "checkbox Toggle alone does not open a preview");
                await ToggleMarksBox(Box(0));
                await Preview(0);
                Check(PreviewIs(0) && Selected().Count == 0 && Box(0).IsChecked == false,
                    "row selection highlights and previews that folder without checking it");
                await ToggleMarksBox(Box(0));
                Check(Selected().SequenceEqual(new[] { all[0] }) && Box(0).IsChecked == true && PreviewIs(0),
                    "checkbox Toggle selects exactly that batch target without changing the preview");
                await ToggleMarksBox(Box(1));
                Check(Selected().SequenceEqual(new[] { all[0], all[1] }) && PreviewIs(0),
                    "checkboxes support multi-select without Ctrl and do not steal the preview");
                await Preview(2);
                Check(PreviewIs(2) && !all[2].IsSelected && Selected().SequenceEqual(new[] { all[0], all[1] })
                    && list.SelectedItems.Count == 1 && !Row(0).IsSelected && !Row(1).IsSelected,
                    "checking Alpha/Beta then selecting Gamma previews only Gamma but targets only Alpha/Beta");
                var detailAnimation = typeof(MarksPage).GetField("_detailAnim", flags).GetValue(page);
                await ToggleMarksBox(Box(0));
                Check(Selected().SequenceEqual(new[] { all[1] }) && Box(0).IsChecked == false && PreviewIs(2),
                    "unchecking a different folder preserves the preview");
                await ToggleMarksBox(Box(2));
                await ToggleMarksBox(Box(2));
                Check(PreviewIs(2) && !all[2].IsSelected && Selected().SequenceEqual(new[] { all[1] })
                    && ReferenceEquals(detailAnimation, typeof(MarksPage).GetField("_detailAnim", flags).GetValue(page)),
                    "checking and unchecking the preview row never closes or restarts its drawer");
                Check(MarksPage.ItemFromRowContent(Name(0)) == all[0] && !all[0].IsSelected,
                    "double-click target is the clicked row rather than a previously checked row");
                Check(MarksPage.ItemFromRowContent(Box(1)) == null,
                    "double-clicking the checkbox never opens a folder");

                typeof(MarksPage).GetMethod("SelectAll_Click", flags).Invoke(page, new object[] { null, null });
                await Task.Delay(80);
                Check(Selected().Count == 3 && Enumerable.Range(0, 3).All(index => Box(index).IsChecked == true) && PreviewIs(2),
                    "Select All checks every visible folder and preserves the current preview");
                typeof(MarksPage).GetMethod("ClearSelection_Click", flags).Invoke(page, new object[] { null, null });
                await Task.Delay(80);
                Check(Selected().Count == 0 && Enumerable.Range(0, 3).All(index => Box(index).IsChecked == false) && PreviewIs(2)
                    && ReferenceEquals(detailAnimation, typeof(MarksPage).GetField("_detailAnim", flags).GetValue(page)),
                    "Clear Selection unchecks every visible folder without closing or restarting the preview");
                Box(1).IsChecked = true;
                var oldPreview = list.SelectedItem;
                // Model replacement matches LoadMarks, without reading/writing any tracking files.
                var refreshed = all.Select(item => new FolderItem
                {
                    Path = item.Path, Name = item.Name, ColorTitle = item.ColorTitle,
                    CacheText = "已刷新", DirText = item.DirText, DotBrush = item.DotBrush
                }).ToList();
                all.Clear();
                all.AddRange(refreshed);
                applyFilter.Invoke(page, null);
                await Task.Delay(80);
                Check(Selected().SequenceEqual(new[] { all[1] }) && Box(1).IsChecked == true && PreviewIs(2)
                    && !ReferenceEquals(oldPreview, list.SelectedItem)
                    && ((TextBlock)page.FindName("DetailMeta")).Text.Contains("已刷新"),
                    "refresh with new model objects restores checks and the independent preview by path");
                typeof(MarksPage).GetField("_query", flags).SetValue(page, "Beta");
                applyFilter.Invoke(page, null);
                await Task.Delay(80);
                Check(Selected().SequenceEqual(new[] { all[1] }) && NoPreview(),
                    "filtering out Gamma clears its preview instead of previewing checked Beta");
                await Preview(1);
                applyFilter.Invoke(page, null);
                await Task.Delay(80);
                Check(PreviewIs(1) && Selected().SequenceEqual(new[] { all[1] }),
                    "filter rebuild preserves a matching preview and checkbox independently");
                typeof(MarksPage).GetField("_query", flags).SetValue(page, "Gamma");
                applyFilter.Invoke(page, null);
                Check(Selected().Count == 0 && NoPreview(), "hidden rows are neither batch targets nor stale previews");
                await Preview(2);
                Check(PreviewIs(2) && Selected().Count == 0, "previewing an unchecked filtered row never adds a batch target");
                typeof(MarksPage).GetField("_query", flags).SetValue(page, "");
                applyFilter.Invoke(page, null);
                await Task.Delay(80);
                Check(PreviewIs(2) && Selected().Count == 0, "clearing the filter preserves the preview without restoring hidden checks");
                Box(0).IsChecked = true;
                var group = ((IEnumerable<FolderGroup>)typeof(MarksPage).GetField("_groups", flags).GetValue(page)).First();
                var header = new Button { DataContext = group };
                var toggleGroup = typeof(MarksPage).GetMethod("GroupHeader_Click", flags);
                toggleGroup.Invoke(page, new object[] { header, null });
                await Task.Delay(350);
                Check(group.Count == 0 && Selected().Count == 0 && all.All(item => !item.IsSelected) && NoPreview(),
                    "collapsing the preview group clears its highlight and checks without leaving hidden targets");
                toggleGroup.Invoke(page, new object[] { header, null });
                await Task.Delay(400);
                Check(group.Count == 3 && Selected().Count == 0 && Enumerable.Range(0, 3).All(index => Box(index).IsChecked == false)
                    && all.All(item => Math.Abs(item.RowHeight - 44) < 0.1) && NoPreview(),
                    "expanding a group restores natural row height without phantom checks or automatic preview");
                Box(0).IsChecked = true;
                Box(1).IsChecked = true;
                await Preview(2);
                await Task.Delay(320);
                Check(panel.Visibility == Visibility.Visible && PreviewIs(2) && Selected().Count == 2 && Box(2).IsChecked == false,
                    "preview drawer stays visible with a different independent batch selection");
                Check(Find<Microsoft.UI.Xaml.Controls.Primitives.ListViewItemPresenter>(Row(2)).SelectionCheckMarkVisualEnabled == false,
                    "native row preview never draws a second selection checkmark over the batch checkbox");
                bool CorrectCheckGlyphs() => ((SolidColorBrush)Find<AnimatedIcon>(Box(2)).Foreground).Color.A == 0
                    && ((SolidColorBrush)Find<AnimatedIcon>(Box(0)).Foreground).Color.A > 0
                    && ((SolidColorBrush)Find<AnimatedIcon>(Box(1)).Foreground).Color.A > 0;
                Check(CorrectCheckGlyphs(), "recycled unchecked checkbox hides its residual animated glyph while checked targets retain theirs");
                await Capture(surface, "marks-independent-preview-light.png", crop: false);
                surface.RequestedTheme = ElementTheme.Dark;
                await Task.Delay(80);
                Check(PreviewIs(2) && Selected().Count == 2 && surface.ActualTheme == ElementTheme.Dark,
                    "dark theme preserves row highlight, preview and independent batch checks");
                Check(CorrectCheckGlyphs(), "dark theme also distinguishes actual checks from the unchecked preview row");
                await Capture(surface, "marks-independent-preview-dark.png", crop: false);
            }
            finally { window.Close(); }
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            {
                var child = VisualTreeHelper.GetChild(root, index);
                yield return child;
                foreach (var nested in Descendants(child)) yield return nested;
            }
        }

        private static async Task ToggleMarksBox(CheckBox checkbox)
        {
            // Invoke the real control's accessibility action. No global cursor/focus
            // is needed, so the probe cannot send clicks to another desktop app.
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(checkbox) ?? new CheckBoxAutomationPeer(checkbox);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
            await Task.Delay(80);
        }
    }
}
