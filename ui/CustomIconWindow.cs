using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using FolderMarker.WinUI3.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace FolderMarker.WinUI3
{
    internal sealed class CustomIconWindow : Window
    {
        private readonly string[] _folders;
        private readonly Func<Task<string>> _pickFile;
        private readonly Grid _root;
        private readonly Button _choose;
        private readonly Button _close;
        private readonly Image _preview;
        private readonly FontIcon _placeholder;
        private readonly TextBlock _fileName;
        private readonly TextBlock _fileInfo;
        private readonly TextBlock _previewHint;
        private readonly StackPanel _progressPanel;
        private readonly ProgressBar _progress;
        private readonly TextBlock _progressText;
        private readonly InfoBar _result;
        private readonly Expander _failureDetails;
        private readonly TextBlock _failureText;
        private readonly Style _accentStyle;
        private bool _working;
        private bool _completed;
        private int _operation;

        // The picker is a user action, never a Loaded/Activated side effect.
        // Inject only this OS boundary so UI checks can cancel without touching files.
        internal CustomIconWindow(string[] folders, Func<Task<string>> pickFile = null)
        {
            _folders = folders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            _pickFile = pickFile ?? PickFile;
            Title = "自定义文件夹图标";
            // Keep ThemeResource expressions alive: copied brushes freeze the startup theme.
            _root = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
                <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                      Background="{ThemeResource SolidBackgroundFillColorBaseBrush}">
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto" />
                        <RowDefinition Height="*" />
                        <RowDefinition Height="Auto" />
                    </Grid.RowDefinitions>
                    <Grid x:Name="TitleBar" Style="{StaticResource WindowTitleBarStyle}">
                        <StackPanel Orientation="Horizontal" Spacing="10" VerticalAlignment="Center">
                            <Image x:Name="TitleBarIcon" Style="{StaticResource WindowTitleIconStyle}" />
                            <TextBlock x:Name="TitleBarText" Text="自定义文件夹图标"
                                       Style="{StaticResource WindowTitleTextStyle}" />
                        </StackPanel>
                    </Grid>
                    <ScrollViewer Grid.Row="1" VerticalScrollBarVisibility="Auto"
                                  HorizontalScrollBarVisibility="Disabled">
                        <StackPanel Padding="28,12,28,24" Spacing="20">
                            <StackPanel Spacing="6">
                                <TextBlock Text="为文件夹换个图标" FontSize="24" FontWeight="SemiBold" />
                                <TextBlock x:Name="TargetText" FontSize="13" TextWrapping="Wrap"
                                           Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                            </StackPanel>
                            <Border CornerRadius="8" Padding="20" BorderThickness="1"
                                    BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
                                    Background="{ThemeResource CardBackgroundFillColorDefaultBrush}">
                                <Grid ColumnSpacing="20" MinHeight="100">
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="100" />
                                        <ColumnDefinition Width="*" />
                                    </Grid.ColumnDefinitions>
                                    <Border Width="100" Height="100" CornerRadius="8"
                                            Background="{ThemeResource SubtleFillColorSecondaryBrush}">
                                        <Grid>
                                            <FontIcon x:Name="Placeholder" Glyph="&#xE8B7;" FontSize="40"
                                                      Foreground="{ThemeResource AccentTextFillColorPrimaryBrush}" />
                                            <Image x:Name="IconPreview" Width="76" Height="76"
                                                   Stretch="Uniform" Visibility="Collapsed"
                                                   AutomationProperties.Name="所选图标预览" />
                                        </Grid>
                                    </Border>
                                    <StackPanel Grid.Column="1" Spacing="7" VerticalAlignment="Center">
                                        <TextBlock x:Name="FileName" Text="选择你喜欢的图标" FontSize="15"
                                                   FontWeight="SemiBold" TextTrimming="CharacterEllipsis" />
                                        <TextBlock x:Name="FileInfo" Text="从电脑中选择图标或图片" FontSize="12"
                                                   TextWrapping="Wrap" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                        <TextBlock x:Name="PreviewHint" Text="等比例缩放，保留透明背景" FontSize="12"
                                                   TextWrapping="Wrap" Foreground="{ThemeResource TextFillColorTertiaryBrush}" />
                                    </StackPanel>
                                </Grid>
                            </Border>
                            <StackPanel Spacing="6">
                                <TextBlock Text="ICO、PNG、JPG / JPEG  ·  最大 1024 × 1024 像素、2 MB"
                                           FontSize="12" TextWrapping="Wrap"
                                           Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                <TextBlock Text="替换整个文件夹图标；图片不会裁切，JPG 原背景保留。"
                                           FontSize="12" TextWrapping="Wrap"
                                           Foreground="{ThemeResource TextFillColorTertiaryBrush}" />
                            </StackPanel>
                            <StackPanel x:Name="ProgressPanel" Spacing="10" Visibility="Collapsed">
                                <TextBlock x:Name="ProgressText" FontSize="12" TextWrapping="Wrap"
                                           Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                <ProgressBar x:Name="Progress" Minimum="0" Maximum="100" />
                            </StackPanel>
                            <InfoBar x:Name="Result" IsOpen="False" IsClosable="False" Severity="Success" />
                            <Expander x:Name="FailureDetails" Header="查看未完成的文件夹"
                                      HorizontalAlignment="Stretch" Visibility="Collapsed">
                                <TextBlock x:Name="FailureText" FontSize="12" TextWrapping="Wrap"
                                           IsTextSelectionEnabled="True" />
                            </Expander>
                        </StackPanel>
                    </ScrollViewer>
                    <Border Grid.Row="2" Padding="28,16" BorderThickness="0,1,0,0"
                            BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
                            Background="{ThemeResource CardBackgroundFillColorDefaultBrush}">
                        <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Spacing="12">
                            <Button x:Name="ChooseButton" Content="选择文件" MinWidth="112"
                                    Style="{StaticResource AccentButtonStyle}" />
                            <Button x:Name="CloseButton" Content="关闭" MinWidth="88" />
                        </StackPanel>
                    </Border>
                </Grid>
                """);
            T Find<T>(string name) where T : class => (T)_root.FindName(name);
            _choose = Find<Button>("ChooseButton");
            _close = Find<Button>("CloseButton");
            _preview = Find<Image>("IconPreview");
            _placeholder = Find<FontIcon>("Placeholder");
            _fileName = Find<TextBlock>("FileName");
            _fileInfo = Find<TextBlock>("FileInfo");
            _previewHint = Find<TextBlock>("PreviewHint");
            _progressPanel = Find<StackPanel>("ProgressPanel");
            _progress = Find<ProgressBar>("Progress");
            _progressText = Find<TextBlock>("ProgressText");
            _result = Find<InfoBar>("Result");
            _failureDetails = Find<Expander>("FailureDetails");
            _failureText = Find<TextBlock>("FailureText");
            _accentStyle = _choose.Style;
            Find<TextBlock>("TargetText").Text = $"将所选图片应用到 {_folders.Length} 个文件夹";
            Content = _root;
            AppTheme.ApplyToWindow(this, AppTheme.Current);
            WindowIcon.Apply(this, Find<Image>("TitleBarIcon"));
            WindowTitleBar.Apply(this, Find<Grid>("TitleBar"));
            if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsMaximizable = false;
            double scale = Math.Max(1, GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0);
            int width = (int)(580 * scale), height = (int)(510 * scale);
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            if (area != null)
            {
                width = Math.Min(width, area.WorkArea.Width);
                height = Math.Min(height, area.WorkArea.Height);
                AppWindow.Resize(new Windows.Graphics.SizeInt32(width, height));
                AppWindow.Move(new Windows.Graphics.PointInt32(
                    area.WorkArea.X + (area.WorkArea.Width - width) / 2,
                    area.WorkArea.Y + (area.WorkArea.Height - height) / 2));
            }
            else AppWindow.Resize(new Windows.Graphics.SizeInt32(width, height));
            _choose.Click += async (s, e) => await ChooseAndApply();
            _close.Click += (s, e) => Close();
            AppWindow.Closing += (s, e) => { if (_working) e.Cancel = true; };
        }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        private async Task<string> PickFile()
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            foreach (string extension in new[] { ".ico", ".png", ".jpg", ".jpeg" }) picker.FileTypeFilter.Add(extension);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            return (await picker.PickSingleFileAsync())?.Path;
        }

        private void ShowResult(IReadOnlyList<string> failed)
        {
            int succeeded = _folders.Length - failed.Count;
            _completed = succeeded > 0;
            _result.Severity = failed.Count == 0 ? InfoBarSeverity.Success
                : succeeded > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
            _result.Title = failed.Count == 0 ? $"已应用到 {succeeded} 个文件夹"
                : $"成功 {succeeded} 个，未完成 {failed.Count} 个";
            _result.Message = failed.Count == 0 ? "已保存独立副本，删除原图不影响显示。"
                : "请检查文件夹路径和写入权限，再重新选择文件重试。";
            _result.IsOpen = true;
            _failureText.Text = string.Join("\n", failed.Take(20))
                + (failed.Count > 20 ? $"\n另有 {failed.Count - 20} 项，详见日志。" : "");
            _failureDetails.IsExpanded = false;
            _failureDetails.Visibility = failed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            _choose.Content = _completed ? "重新选择" : "选择文件";
            _close.Content = _completed ? "完成" : "关闭";
            _choose.Style = _completed ? null : _accentStyle;
            _close.Style = _completed ? _accentStyle : null;
        }

        private async Task ShowPreview(byte[] icon, string path)
        {
            // Render the validated ICO, not the unbounded original file. Preview failure
            // must never prevent otherwise valid icons from being applied.
            _fileName.Text = Path.GetFileName(path);
            ToolTipService.SetToolTip(_fileName, Path.GetFileName(path));
            _fileInfo.Text = Path.GetExtension(path).TrimStart('.').ToUpperInvariant() + " · 图标预览";
            _preview.Source = null;
            _preview.Visibility = Visibility.Collapsed;
            _placeholder.Visibility = Visibility.Visible;
            try
            {
                var image = await Task.Run(() =>
                {
                    using var input = new MemoryStream(icon, writable: false);
                    using var source = new System.Drawing.Icon(input, 256, 256);
                    using var bitmap = source.ToBitmap();
                    using var output = new MemoryStream();
                    bitmap.Save(output, System.Drawing.Imaging.ImageFormat.Png);
                    return (Bytes: output.ToArray(), bitmap.Width, bitmap.Height);
                });
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(image.Bytes);
                    await writer.StoreAsync();
                }
                stream.Seek(0);
                var bitmapImage = new BitmapImage();
                await bitmapImage.SetSourceAsync(stream);
                _preview.Source = bitmapImage;
                _preview.Visibility = Visibility.Visible;
                _placeholder.Visibility = Visibility.Collapsed;
                _fileInfo.Text += $" · {image.Width} × {image.Height}";
                _previewHint.Text = "完整替换，不裁切、不拉伸";
            }
            catch (Exception ex)
            {
                _previewHint.Text = "无法显示预览，不影响应用图标";
                App.LogCrash("CustomIcon preview", ex);
            }
        }

        private async Task ChooseAndApply()
        {
            if (_working) return;
            _working = true;
            _choose.IsEnabled = _close.IsEnabled = false;
            int operation = ++_operation;
            try
            {
                string selected = await _pickFile();
                // Cancel leaves the window, previous result and preview intact.
                if (selected == null) return;
                _result.IsOpen = false;
                _failureDetails.Visibility = Visibility.Collapsed;
                _progressPanel.Visibility = Visibility.Visible;
                _progress.IsIndeterminate = true;
                _progressText.Text = "正在校验和准备图标…";
                // Decode completely before importing or modifying any target folder.
                byte[] icon = await Task.Run(() => CustomIconImage.Load(selected));
                await ShowPreview(icon, selected);
                _progress.IsIndeterminate = false;
                _progress.Value = 0;
                _progressText.Text = $"正在应用到文件夹 · 0 / {_folders.Length}";
                var failed = new List<string>();
                int done = 0;
                var dispatcher = DispatcherQueue;
                await Task.Run(() =>
                {
                    string token = global::Program.UiImportCustomIcon(icon);
                    foreach (string folder in _folders)
                    {
                        if (!global::Program.UiSetImportedIcon(folder, token))
                        {
                            failed.Add(folder);
                            App.LogCrash("CustomIcon target", new IOException("未能设置图标：" + folder));
                        }
                        int current = ++done;
                        dispatcher.TryEnqueue(() =>
                        {
                            // Late progress cannot overwrite a completed/new operation.
                            if (!_working || operation != _operation) return;
                            _progress.Value = current * 100.0 / _folders.Length;
                            _progressText.Text = $"正在应用到文件夹 · {current} / {_folders.Length}";
                        });
                    }
                });
                ShowResult(failed);
            }
            catch (Exception ex)
            {
                _result.Severity = InfoBarSeverity.Error;
                _result.Title = "未能完成设置";
                _result.Message = ex.Message;
                _result.IsOpen = true;
                App.LogCrash("CustomIcon", ex);
            }
            finally
            {
                _working = false;
                _progress.IsIndeterminate = false;
                _progressPanel.Visibility = Visibility.Collapsed;
                _choose.IsEnabled = _close.IsEnabled = true;
                UpdateButtons();
            }
        }
    }
}
