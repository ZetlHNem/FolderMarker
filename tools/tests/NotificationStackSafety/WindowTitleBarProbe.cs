using System;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FolderMarker.WinUI3
{
    internal sealed partial class StackProbeApp
    {
        private async Task VerifyWindowTitleBars(CustomIconWindow custom)
        {
            // Return-only mode and fictitious folder: never applies a color or writes marks.
            var picker = new ColorPickerWindow(@"C:\FM-Probe-Does-Not-Exist", true);
            ((DispatcherTimer)typeof(ColorPickerWindow).GetField("_themeTimer",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(picker)).Stop();
            picker.Activate();
            var customRoot = (Grid)custom.Content;
            var pickerRoot = (Grid)picker.Content;
            var customTitle = (Grid)customRoot.FindName("TitleBar");
            var pickerTitle = (Grid)pickerRoot.FindName("AppTitleBar");
            foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
            {
                AppTheme.ApplyToWindow(custom, theme);
                AppTheme.ApplyToWindow(picker, theme);
                await Task.Delay(120);
                foreach (var pair in new[] { (window: (Window)custom, root: customRoot, title: customTitle),
                    (window: (Window)picker, root: pickerRoot, title: pickerTitle) })
                {
                    var icon = (Image)pair.root.FindName("TitleBarIcon");
                    var text = (TextBlock)pair.root.FindName("TitleBarText");
                    Check(pair.window.ExtendsContentIntoTitleBar && pair.title.ActualHeight == 48
                        && pair.window.AppWindow.TitleBar.PreferredHeightOption == TitleBarHeightOption.Tall,
                        pair.window.Title + ": actual title and native caption buttons use 48px chrome in " + theme);
                    Check(icon.ActualWidth == 24 && icon.ActualHeight == 24
                        && ((BitmapImage)icon.Source).UriSource.LocalPath.EndsWith("app-1024.png")
                        && text.FontSize == 13 && text.FontWeight.Weight == 600,
                        pair.window.Title + ": rendered icon and title match management window in " + theme);
                    Check(pair.title.ActualTheme == theme && pair.window.AppWindow.TitleBar.ButtonForegroundColor
                        .GetValueOrDefault().Equals(theme == ElementTheme.Dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black),
                        pair.window.Title + ": title and caption button colors follow " + theme);
                }
                await Capture(customRoot, "titlebar-custom-" + theme + ".png", crop: false);
                await Capture(pickerRoot, "titlebar-picker-" + theme + ".png", crop: false);
            }
            var hex = (TextBox)pickerRoot.FindName("HexBox");
            hex.Text = "#A1B2C3";
            await Task.Delay(100); // TextChanged is delivered through the UI dispatcher.
            Check(((NumberBox)pickerRoot.FindName("RBox")).Value == 161
                && ((NumberBox)pickerRoot.FindName("GBox")).Value == 178
                && ((NumberBox)pickerRoot.FindName("BBox")).Value == 195,
                "picker HEX/RGB editing still works with custom title bar");
            var scroll = (ScrollViewer)pickerRoot.Children[1];
            scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
            await Task.Delay(100);
            var apply = (Button)pickerRoot.FindName("ApplyButton");
            var point = apply.TransformToVisual(pickerRoot).TransformPoint(new Windows.Foundation.Point());
            Check(point.Y >= 48 && point.Y + apply.ActualHeight <= pickerRoot.ActualHeight + 1,
                "picker actions remain reachable below the reserved title bar");
            picker.Close();
            custom.Activate();
        }
    }
}
