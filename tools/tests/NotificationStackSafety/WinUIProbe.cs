using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3
{
    // Build-only probe: uses the real App resources, pages and persistent host; never starts MainWindow,
    // changes a settings control, registers a menu, or touches the installed processes.
    internal sealed partial class StackProbeApp : App
    {
        internal static string Output;
        private Window _window;
        private int _passed;

        protected override async void OnLaunched(LaunchActivatedEventArgs args)
        {
            if (SetupCompletion) { await VerifySetupCompletion(); return; }
            SynchronizationContext.SetSynchronizationContext(
                new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(
                    Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()));
            try
            {
                int pickerCalls = 0;
                TaskCompletionSource<string> pendingPicker = null;
                var custom = new CustomIconWindow(new[] { @"C:\FM-Probe-Does-Not-Exist", @"c:\fm-probe-does-not-exist", @"D:\FM-Probe-Does-Not-Exist" },
                    () => { pickerCalls++; return pendingPicker?.Task ?? Task.FromResult<string>(null); });
                bool customClosed = false;
                custom.Closed += (s, e) => customClosed = true;
                custom.Activate();
                await Task.Delay(300);
                await VerifyTrayMenuCommands();
                var customRoot = (FrameworkElement)custom.Content;
                var intro = Find<TextBlock>(customRoot);
                Check(custom.Title == "自定义文件夹图标" && intro != null, "custom icon window loads with real app resources");
                string allText = TextOf(customRoot);
                Check(allText.Contains("2 个文件夹") && allText.Contains("1024") && allText.Contains("2 MB"), "custom icon UI shows deduplicated count and approved limits");
                Check(Find<Button>(customRoot)?.IsEnabled == true, "custom icon UI is usable before selecting an image");
                T Named<T>(string name) where T : class => (T)((Grid)customRoot).FindName(name);
                var choose = Named<Button>("ChooseButton");
                var close = Named<Button>("CloseButton");
                var result = Named<InfoBar>("Result");
                var progress = Named<StackPanel>("ProgressPanel");
                var chooseMethod = typeof(CustomIconWindow).GetMethod("ChooseAndApply", BindingFlags.Instance | BindingFlags.NonPublic);
                var resultMethod = typeof(CustomIconWindow).GetMethod("ShowResult", BindingFlags.Instance | BindingFlags.NonPublic);
                Check(pickerCalls == 0 && (string)choose.Content == "选择文件", "opening custom icon window never opens the picker");
                Check(!result.IsOpen && progress.Visibility == Visibility.Collapsed, "idle state has no stale result or progress line");
                await (Task)chooseMethod.Invoke(custom, null);
                Check(pickerCalls == 1 && !customClosed && choose.IsEnabled && close.IsEnabled,
                    "cancelling picker keeps the window open and restores both buttons");
                pendingPicker = new TaskCompletionSource<string>();
                Task choosing = (Task)chooseMethod.Invoke(custom, null);
                Check(!choose.IsEnabled && !close.IsEnabled, "pending picker disables duplicate actions");
                await (Task)chooseMethod.Invoke(custom, null);
                Check(pickerCalls == 2, "rapid repeated choose actions launch only one picker");
                pendingPicker.SetResult(null);
                await choosing;
                pendingPicker = null;
                Check(choose.IsEnabled && !customClosed, "second cancellation also leaves the window usable");
                await VerifyWindowTitleBars(custom);
                foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
                {
                    AppTheme.ApplyToWindow(custom, theme);
                    await Task.Delay(100);
                    Check(customRoot.ActualTheme == theme, "custom icon UI supports " + theme + " theme");
                    var background = ((SolidColorBrush)((Grid)customRoot).Background).Color;
                    Check(theme == ElementTheme.Light ? background.R > 200 : background.R < 80,
                        "custom icon background follows " + theme + " theme with readable contrast");
                    await Capture(customRoot, "custom-icon-" + theme + ".png", crop: false);
                }
                byte[] previewIcon;
                using (var sample = new System.Drawing.Bitmap(128, 128))
                using (var graphics = System.Drawing.Graphics.FromImage(sample))
                using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new System.Drawing.Rectangle(0, 0, 128, 128), System.Drawing.Color.MediumTurquoise,
                    System.Drawing.Color.RoyalBlue, 45f))
                using (var png = new MemoryStream())
                {
                    graphics.Clear(System.Drawing.Color.Transparent);
                    graphics.FillEllipse(brush, 8, 8, 112, 112);
                    sample.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                    previewIcon = CustomIconImage.ConvertImage(png.ToArray(), ".png");
                }
                await (Task)typeof(CustomIconWindow).GetMethod("ShowPreview", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(custom, new object[] { previewIcon, "Ocean.png" });
                Check(Named<Image>("IconPreview").Source != null && Named<Image>("IconPreview").Visibility == Visibility.Visible
                    && Named<FontIcon>("Placeholder").Visibility == Visibility.Collapsed,
                    "validated multi-frame ICO renders a real preview with no disk writes");
                resultMethod.Invoke(custom, new object[] { Array.Empty<string>() });
                Check(result.IsOpen && result.Severity == InfoBarSeverity.Success && result.Title.Contains("2")
                    && progress.Visibility == Visibility.Collapsed, "success shows folder count without a completed progress line");
                Check((string)choose.Content == "重新选择" && (string)close.Content == "完成" && close.Style != null && choose.Style == null,
                    "successful result makes Done primary and reselect secondary");
                string previousTitle = result.Title;
                await (Task)chooseMethod.Invoke(custom, null);
                Check(result.Title == previousTitle && result.IsOpen && Named<Image>("IconPreview").Source != null && !customClosed,
                    "cancelling reselect preserves the last result and preview");
                foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
                {
                    AppTheme.ApplyToWindow(custom, theme);
                    await Task.Delay(120);
                    await Capture(customRoot, "custom-icon-success-" + theme + ".png", crop: false);
                }
                resultMethod.Invoke(custom, new object[] { new[] { @"D:\FM-Probe-Does-Not-Exist" } });
                Check(result.Severity == InfoBarSeverity.Warning && Named<Expander>("FailureDetails").Visibility == Visibility.Visible
                    && !Named<Expander>("FailureDetails").IsExpanded, "partial failure is a warning with collapsed path details");
                await Task.Delay(100);
                await Capture(customRoot, "custom-icon-partial.png", crop: false);
                Named<Expander>("FailureDetails").IsExpanded = true;
                custom.AppWindow.Resize(new Windows.Graphics.SizeInt32(440, 510));
                await Task.Delay(150);
                var choosePosition = choose.TransformToVisual(customRoot).TransformPoint(new Windows.Foundation.Point());
                var closePosition = close.TransformToVisual(customRoot).TransformPoint(new Windows.Foundation.Point());
                Check(choosePosition.X >= 0 && closePosition.X + close.ActualWidth <= customRoot.ActualWidth
                    && closePosition.Y + close.ActualHeight <= customRoot.ActualHeight,
                    "narrow window retains visible bottom actions with expanded failure details");
                Check(Named<TextBlock>("FailureText").Text.Contains(@"D:\FM-Probe"), "expanded details retain selectable failed paths");
                await Capture(customRoot, "custom-icon-narrow.png", crop: false);
                resultMethod.Invoke(custom, new object[] { new[] { @"C:\FM-Probe-Does-Not-Exist", @"D:\FM-Probe-Does-Not-Exist" } });
                Check(result.Severity == InfoBarSeverity.Error && (string)choose.Content == "选择文件" && choose.Style != null,
                    "all-failed state exposes a primary retry action");
                resultMethod.Invoke(custom, new object[] { Array.Empty<string>() });
                Check(Named<Expander>("FailureDetails").Visibility == Visibility.Collapsed && Named<TextBlock>("FailureText").Text == "",
                    "a successful retry removes stale failure paths");
                await VerifyMarksSelection();
                var frame = new Frame();
                var stack = new NotificationStack
                {
                    IsGlobalHost = true,
                    CardStyle = (Style)Resources["AppNotificationStyle"],
                    MaxWidth = 380,
                    Margin = new Thickness(24, 0, 24, 24),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom
                };
                stack.SetShadowReceiver(frame);
                // Same Frame + sibling overlay arrangement as MainWindow, without
                // its tray/menu/update startup side effects or settings writes.
                var page = new Grid
                {
                    RequestedTheme = ElementTheme.Light,
                    Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 234, 246, 245))
                };
                page.Children.Add(frame);
                page.Children.Add(stack);
                frame.Navigate(typeof(Pages.AppearancePage));
                _window = new Window { Title = "FolderMarker notification stack verification", Content = page };
                _window.AppWindow.Resize(new Windows.Graphics.SizeInt32(640, 420));
                _window.Activate();
                custom.Close();
                await Task.Delay(400);
                Check(Find<NotificationStack>(page) == stack && stack.Children.Count == 0, "persistent host loads with an empty stack");
                Check(Find<NotificationStack>(frame.Content as DependencyObject) == null, "appearance page no longer owns a notification stack");
                var appearance = (Pages.AppearancePage)frame.Content;
                var drawer = (Border)appearance.FindName("FolderStyleDrawer");
                var details = (StackPanel)appearance.FindName("FolderStyleDetails");
                var toggle = typeof(Pages.AppearancePage).GetMethod("ToggleFolderStyleCard", BindingFlags.Instance | BindingFlags.NonPublic);
                Check(details.Visibility == Visibility.Collapsed, "folder style drawer starts collapsed");
                toggle.Invoke(appearance, new object[] { null, null });
                await Task.Delay(400);
                Check(details.Visibility == Visibility.Visible && details.ActualHeight > 100, "folder style drawer expands");
                string[] choices = { "Win10", "Win11", "Mac" };
                for (int i = 0; i < choices.Length; i++)
                {
                    string prefix = "FolderStyle" + choices[i];
                    var radio = (RadioButton)appearance.FindName(prefix + "Radio");
                    var preview = (Image)appearance.FindName(prefix + "Preview");
                    var card = (Border)appearance.FindName(prefix + "Card");
                    Check(preview.Source is BitmapImage img && img.PixelWidth > 0 && card.ActualWidth > 65,
                        choices[i] + " preview decodes inside a visible card");
                    Check(radio.IsChecked == (Engine.FolderIconStyle == i) && (card.BorderThickness.Left == 2) == (Engine.FolderIconStyle == i),
                        choices[i] + " selection matches the saved style");
                }
                Check(((TextBlock)appearance.FindName("FolderStyleSub")).Text == FolderIconStylePolicy.Titles[Engine.FolderIconStyle],
                    "folder drawer header displays the current style");
                await Capture(drawer, "folder-styles.png", crop: false);
                toggle.Invoke(appearance, new object[] { null, null });
                await Task.Delay(350);
                Check(details.Visibility == Visibility.Collapsed, "folder style drawer closes");
                typeof(Pages.AppearancePage).GetMethod("Flash", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(frame.Content, new object[] { "托盘图标已设为彩色" });
                var first = stack.Children.OfType<InfoBar>().Single();
                bool animations = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
                if (animations)
                {
                    Check((double)first.GetAnimationBaseValue(UIElement.OpacityProperty) == 0,
                        "entrance does not publish the final opacity before its first frame");
                    await SampleEntrance(first);
                }
                await Task.Delay(240);
                Check(Math.Abs(first.ActualWidth - 380) < 0.1 && Math.Abs(stack.ActualHeight - 44) < 0.1,
                    "short card uses a stable width and fixed bottom anchor");
                stack.Push("快捷菜单图标已设为跟随系统 0");
                var second = stack.Children.OfType<InfoBar>().Last();
                var oldMotion = MotionFor(stack, second);
                typeof(NotificationStack).GetMethod("Reflow", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(stack, new object[] { true });
                Check(ReferenceEquals(oldMotion, MotionFor(stack, second)),
                    "unchanged reflow keeps the same animation instead of restarting it");
                if (animations)
                {
                    var oldOpacity = (double)first.GetAnimationBaseValue(UIElement.OpacityProperty);
                    Check(oldOpacity > 0.99, "old card keeps its visible base opacity during repositioning");
                    await SampleRapidRetargets(stack);
                }
                for (int i = 1; i <= 5; i++)
                {
                    stack.Push("快捷菜单图标已设为跟随系统 " + i);
                    await Task.Delay(70);
                    Check(stack.Children.Count <= 5, "rendered visual count never exceeds five");
                }
                await Task.Delay(450);
                var cards = stack.Children.OfType<InfoBar>().ToArray();
                Check(cards.Length == 5 && cards[^1].Message.EndsWith("5"), "newest card is last and oldest was evicted");
                Check(cards.Select(b => Canvas.GetZIndex(b)).SequenceEqual(new[] { 0, 1, 2, 3, 4 }), "paint order puts newest in front");
                var back = (CompositeTransform)cards[0].RenderTransform;
                var front = (CompositeTransform)cards[^1].RenderTransform;
                Check(back.TranslateY < front.TranslateY && back.ScaleX < front.ScaleX && front.ScaleX == 1,
                    "old cards move upward and shrink behind the full-size front");
                Check(cards.All(b => b.Opacity > 0), "cards are visible after animation");
                Check(cards.All(b => Math.Abs(b.Opacity - 1) < 0.001), "all settled shells stay fully opaque");
                Check(cards.Take(cards.Length - 1).All(b => ContentFor(b).Opacity < 0.001)
                    && ContentFor(cards[^1]).Opacity > 0.999, "back cards hide foreground while newest keeps text and native success icon");
                Check(cards.All(b => Math.Abs(b.ActualHeight - cards[^1].ActualHeight) < 0.1),
                    "all collapsed shells share the front card height");
                Check(Math.Abs(stack.ActualHeight - 44) < 0.1, "stack anchor is unchanged after rapid pushes");
                await Capture(page, "stack-light.png");
                var light = ((SolidColorBrush)cards[^1].Background).Color;
                page.RequestedTheme = ElementTheme.Dark;
                page.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 30, 36, 39));
                await Task.Delay(180);
                Check(cards[^1].ActualTheme == ElementTheme.Dark
                    && ((SolidColorBrush)cards[^1].Background).Color != light, "existing cards follow dark theme");
                await Capture(page, "stack-dark.png");

                page.Width = 230;
                page.HorizontalAlignment = HorizontalAlignment.Right;
                await Task.Delay(180);
                Check(cards[^1].ActualWidth <= 182 && cards[^1].ActualHeight > 44, "narrow layout wraps without overflowing margins");
                await Task.Delay(300);
                Check(cards.All(b => Math.Abs(b.ActualHeight - cards[^1].ActualHeight) < 0.1),
                    "narrow wrapped front resizes every collapsed shell together");
                await Capture(page, "stack-narrow.png");

                _window.Content = new Grid();
                await Task.Delay(100);
                Check(stack.Children.Count == 0, "page unload clears all visuals");
                page.Width = double.NaN;
                page.HorizontalAlignment = HorizontalAlignment.Stretch;
                _window.Content = page;
                await Task.Delay(100);
                stack.Push("older");
                await Task.Delay(1800);
                stack.Push("newer");
                await Task.Delay(1150);
                DumpState(stack, "independent-expiry");
                Check(stack.Children.OfType<InfoBar>().Single().Message == "newer", "older expires independently without removing newer");
                await Task.Delay(1900);
                Check(stack.Children.Count == 0, "latest expires and stack empties");
                stack.Push("after reload");
                await Task.Delay(250);
                Check(stack.Children.Count == 1, "stack remains usable after unload and reload");
                stack.Push("窄窗口通知会换行，入场过程中调整宽度也不应打断其他卡片");
                await Task.Delay(40);
                page.Width = 230;
                page.HorizontalAlignment = HorizontalAlignment.Right;
                await Task.Delay(500);
                var resized = stack.Children.OfType<InfoBar>().ToArray();
                var resizedBack = (CompositeTransform)resized[0].RenderTransform;
                var resizedFront = (CompositeTransform)resized[^1].RenderTransform;
                Check(resized.All(b => b.ActualWidth <= 182) && Math.Abs(resizedFront.TranslateY - (44 - resized[^1].ActualHeight)) < 0.1
                    && Math.Abs(resizedBack.TranslateY - (resizedFront.TranslateY - 14)) < 0.1
                    && Math.Abs(resized[0].ActualHeight - resized[^1].ActualHeight) < 0.1,
                    "resize during entrance preserves common height and fixed bottom alignment");
                _window.Content = new Grid();
                await Task.Delay(100);
                _window.Content = page;
                await Task.Delay(100);
                stack.Push("fading-oldest");
                if (animations)
                {
                    await Task.Delay(2500);
                    var closingWait = System.Diagnostics.Stopwatch.StartNew();
                    while (!HasClosing(stack) && closingWait.ElapsedMilliseconds < 500) await Task.Delay(10);
                    Check(HasClosing(stack), "expiry enters a closing state before removing the visual");
                }
                for (int i = 0; i < 6; i++)
                {
                    stack.Push("closing-burst " + i);
                    Check(stack.Children.Count <= 5, "eviction during a close keeps the strict five-visual cap");
                }
                await Task.Delay(500);
                Check(stack.Children.Count == 5 && stack.Children.OfType<InfoBar>().Last().Message == "closing-burst 5",
                    "stale close completion never removes a replacement card");

                // Isolate routing tests from the animation/expiry scenarios above.
                _window.Content = new Grid();
                await Task.Delay(100);
                AppNotifications.Show("no host: never replay");
                Check(stack.Children.Count == 0, "unloaded global host ignores requests");
                page.Width = double.NaN;
                page.HorizontalAlignment = HorizontalAlignment.Stretch;
                _window.Content = page;
                await Task.Delay(100);
                Check(stack.Children.Count == 0, "reloaded host does not replay closed-window notifications");
                AppNotifications.Show("survives navigation");
                var persistent = stack.Children.OfType<InfoBar>().Single();
                var motionBeforeNavigation = MotionFor(stack, persistent);
                frame.Navigate(typeof(Pages.SettingsPage));
                Check(ReferenceEquals(persistent, stack.Children.OfType<InfoBar>().Single())
                    && ReferenceEquals(motionBeforeNavigation, MotionFor(stack, persistent)),
                    "navigating to settings retains the same notification and animation");
                Check(Find<NotificationStack>(frame.Content as DependencyObject) == null,
                    "settings page uses the persistent overlay rather than a second stack");
                typeof(Pages.SettingsPage).GetMethod("Flash", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(frame.Content, new object[] { "settings uses shared service" });
                Check(stack.Children.Count == 2 && stack.Children.OfType<InfoBar>().Last().Message == "settings uses shared service",
                    "settings feedback uses the shared service without editing settings");
                await Task.Run(() => AppNotifications.Show("background operation finished"));
                await Task.Delay(100);
                Check(stack.Children.OfType<InfoBar>().Last().Message == "background operation finished",
                    "worker notification is marshalled to the real WinUI dispatcher");
                frame.Navigate(typeof(Pages.GeneralPage));
                typeof(Pages.GeneralPage).GetMethod("Flash", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(frame.Content, new object[] { "general page operation finished" });
                Check(stack.Children.Count == 4 && stack.Children.OfType<InfoBar>().Last().Message == "general page operation finished",
                    "multiple pages share a single persistent stack");
                frame.Navigate(typeof(Pages.AppearancePage));
                typeof(Pages.AppearancePage).GetMethod("Flash", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(frame.Content, new object[] { "appearance uses shared service" });
                Check(stack.Children.Count == 5 && stack.Children.OfType<InfoBar>().Last().Message == "appearance uses shared service",
                    "appearance feedback routes through the shared service after navigation");
                await Task.Delay(500); // Capture settled cards and completed page transitions.
                await Capture(page, "stack-global.png");

                Task.Run(() =>
                {
                    AppNotifications.Show("queued just before closing");
                    // UI thread stays in GetResult until Deactivate below invalidates
                    // the registration; the dispatcher cannot deliver it early.
                }).GetAwaiter().GetResult();
                // Explicit close is also safe when Unloaded has not happened yet.
                stack.Deactivate();
                AppNotifications.Show("closed before Unloaded");
                await Task.Delay(100);
                Check(stack.Children.Count == 0, "explicit window-close cleanup clears cards and detaches service");
                File.WriteAllText(Path.Combine(Output, "result.txt"), $"PASS {_passed} real WinUI checks\n");
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Output, "result.txt"), "FAIL " + ex);
                Environment.ExitCode = 1;
            }
            finally { _window?.Close(); Exit(); }
        }

        private void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            _passed++;
            File.AppendAllText(Path.Combine(Output, "checks.txt"), "PASS " + name + Environment.NewLine);
        }
        private static object MotionFor(NotificationStack stack, InfoBar bar)
        {
            var entries = (System.Collections.IDictionary)typeof(NotificationStack)
                .GetField("_cards", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stack);
            foreach (var card in entries.Values)
            {
                var type = card.GetType();
                if (ReferenceEquals(type.GetField("Bar", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(card), bar))
                    return type.GetField("Motion", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(card);
            }
            return null;
        }
        private static FrameworkElement ContentFor(InfoBar bar) => (FrameworkElement)typeof(NotificationStack)
            .GetMethod("FindContent", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { bar });
        private static bool HasClosing(NotificationStack stack)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var entries = (System.Collections.IDictionary)typeof(NotificationStack).GetField("_cards", flags).GetValue(stack);
            return entries.Keys.Cast<object>().Any(n => (bool)n.GetType().GetProperty("Closing", flags).GetValue(n));
        }
        private static void DumpState(NotificationStack stack, string name)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var entries = (System.Collections.IDictionary)typeof(NotificationStack).GetField("_cards", flags).GetValue(stack);
            var lines = new List<string>();
            foreach (System.Collections.DictionaryEntry entry in entries)
            {
                var notice = entry.Key;
                var card = entry.Value;
                var bar = (InfoBar)card.GetType().GetField("Bar", flags).GetValue(card);
                var motion = (Microsoft.UI.Xaml.Media.Animation.Storyboard)MotionFor(stack, bar);
                var deadline = (long)notice.GetType().GetProperty("ExpiresAt", flags).GetValue(notice);
                lines.Add($"{bar.Message}: due={deadline - Environment.TickCount64}, closing={notice.GetType().GetProperty("Closing", flags).GetValue(notice)}, opacity={bar.Opacity}, height={bar.Height}, motion={motion?.GetCurrentState()}, time={motion?.GetCurrentTime()}");
            }
            File.WriteAllLines(Path.Combine(Output, name + ".txt"), lines);
        }
        private static Task NextFrame()
        {
            var source = new TaskCompletionSource<bool>();
            EventHandler<object> handler = null;
            handler = (s, e) => { CompositionTarget.Rendering -= handler; source.TrySetResult(true); };
            CompositionTarget.Rendering += handler;
            return source.Task;
        }
        private async Task SampleEntrance(InfoBar bar)
        {
            double previous = 0;
            bool monotonic = true;
            bool intermediate = false;
            var samples = new List<string>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            // Cover the full entrance even on 100/144/240Hz displays, where
            // 32 rendering callbacks finish before the 400ms animation does.
            for (int frame = 0; clock.ElapsedMilliseconds < 600; frame++)
            {
                await NextFrame();
                double opacity = bar.Opacity;
                var transform = (CompositeTransform)bar.RenderTransform;
                samples.Add($"{frame},{clock.ElapsedMilliseconds},{opacity:F5},{transform.TranslateY:F5},{bar.GetAnimationBaseValue(UIElement.OpacityProperty)}");
                if (opacity + 0.03 < previous) monotonic = false;
                if (opacity > 0.02 && opacity < 0.98) intermediate = true;
                previous = opacity;
            }
            // Write after sampling: disk/PNG encoding must not stall the early frames.
            File.WriteAllLines(Path.Combine(Output, "frames.csv"), samples);
            Check(monotonic && intermediate && previous > 0.99,
                "render-frame entrance samples include a smooth fade without dropping back");
        }
        private async Task SampleRapidRetargets(NotificationStack stack)
        {
            bool continuous = true, bounded = true;
            var samples = new List<string>();
            var previous = new Dictionary<InfoBar, double>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int frame = 0; frame < 40; frame++)
            {
                await NextFrame();
                var before = stack.Children.OfType<InfoBar>()
                    .ToDictionary(bar => bar, bar => (bar.Opacity, ((CompositeTransform)bar.RenderTransform).TranslateY));
                if (frame == 4 || frame == 8 || frame == 12 || frame == 16 || frame == 20)
                    stack.Push("快速触发通知 " + frame);
                bounded &= stack.Children.Count <= 5;
                foreach (var bar in stack.Children.OfType<InfoBar>())
                {
                    double opacity = bar.Opacity;
                    double y = ((CompositeTransform)bar.RenderTransform).TranslateY;
                    // Pushing/re-targeting itself must not expose either the old base
                    // value or the new destination for an already visible card.
                    if (before.TryGetValue(bar, out var old))
                        continuous &= Math.Abs(opacity - old.Opacity) < 0.03 && Math.Abs(y - old.TranslateY) < 0.2;
                    if (previous.TryGetValue(bar, out var oldOpacity)) continuous &= opacity >= oldOpacity - 0.16;
                    previous[bar] = opacity;
                    samples.Add($"{frame},{clock.ElapsedMilliseconds},{bar.Message},{opacity:F5},{y:F5}");
                }
            }
            File.WriteAllLines(Path.Combine(Output, "rapid-frames.csv"), samples);
            Check(continuous, "rapid retargets preserve current frames without resetting visible cards");
            Check(bounded, "rapid retargets never render more than five cards");
        }
        private static string TextOf(DependencyObject root)
        {
            string result = root is TextBlock text ? text.Text : "";
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                result += "\n" + TextOf(VisualTreeHelper.GetChild(root, i));
            return result;
        }
        private static T Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T hit) return hit;
                var nested = Find<T>(child);
                if (nested != null) return nested;
            }
            return null;
        }
        private static async Task Capture(FrameworkElement element, string name, bool crop = true)
        {
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(element);
            var buffer = await bitmap.GetPixelsAsync();
            var bytes = new byte[buffer.Length];
            using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(bytes);
            var folder = await StorageFolder.GetFolderFromPathAsync(Output);
            var file = await folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
            using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, bytes);
            uint width = Math.Min(420u, (uint)bitmap.PixelWidth), height = Math.Min(180u, (uint)bitmap.PixelHeight);
            if (crop) encoder.BitmapTransform.Bounds = new BitmapBounds
            {
                X = (uint)bitmap.PixelWidth - width, Y = (uint)bitmap.PixelHeight - height,
                Width = width, Height = height
            };
            await encoder.FlushAsync();
        }
    }

    internal static class StackProbeProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length < 1 || args.Length > 2 || !Path.IsPathFullyQualified(args[0])) return 2;
            if (args.Length == 2 && args[1] != "--setup-completion"
                && args[1] != "--setup-completion=checked"
                && args[1] != "--setup-completion=unchecked"
                && args[1] != "--setup-completion=failed"
                && args[1] != "--setup-completion=launch-failed") return 2;
            StackProbeApp.SetupCompletion = args.Length == 2;
            if (args.Length == 2 && args[1].Contains('='))
                StackProbeApp.SetupCompletionCase = args[1].Substring(args[1].IndexOf('=') + 1);
            Directory.CreateDirectory(args[0]);
            StackProbeApp.Output = args[0];
            Application.Start(initialization =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(
                        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()));
                _ = new StackProbeApp();
            });
            return Environment.ExitCode;
        }
    }
}
