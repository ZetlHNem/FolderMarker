using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3
{
    /// <summary>
    /// Edits the single native folder note value. Explorer's "备注" column
    /// and its hover InfoTip both read this same Shell property.
    /// </summary>
    internal sealed class FolderNoteWindow : Window
    {
        private readonly string _folderPath;
        private readonly string _folderName;
        private readonly Grid _root;
        private readonly TextBox _note;
        private readonly CheckBox _infoTipOption;
        private readonly CheckBox _commentColumnOption;
        private readonly CheckBox _propertiesOption;
        private readonly Button _openPropertiesButton;
        private readonly TextBlock _detailsNote;
        private readonly TextBlock _previewFolderName;
        private readonly TextBlock _infoTipText;
        private readonly TextBlock _status;
        private readonly Button _saveButton;
        private bool _saving;
        private bool _loadedShowCommentColumn;

        internal FolderNoteWindow(string folderPath)
        {
            _folderPath = Path.GetFullPath(folderPath ?? string.Empty);
            string leaf = Path.GetFileName(_folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            _folderName = string.IsNullOrWhiteSpace(leaf) ? _folderPath : leaf;
            Title = "文件夹备注";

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
                            <TextBlock Text="文件夹备注" Style="{StaticResource WindowTitleTextStyle}" />
                        </StackPanel>
                    </Grid>

                    <ScrollViewer Grid.Row="1" VerticalScrollBarVisibility="Auto"
                                  HorizontalScrollBarVisibility="Disabled">
                        <Grid Padding="28,18,28,22" ColumnSpacing="28" RowSpacing="16">
                            <Grid.RowDefinitions>
                                <RowDefinition Height="Auto" />
                                <RowDefinition Height="1" />
                                <RowDefinition Height="Auto" />
                            </Grid.RowDefinitions>
                            <StackPanel Grid.ColumnSpan="2" Spacing="3">
                                <TextBlock x:Name="TargetName" FontSize="22" FontWeight="SemiBold"
                                           TextTrimming="CharacterEllipsis" />
                                <TextBlock x:Name="TargetPath" FontSize="11" TextWrapping="Wrap"
                                           Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                            </StackPanel>
                            <Border Grid.Row="1" Grid.ColumnSpan="2" Height="1"
                                    Background="{ThemeResource CardStrokeColorDefaultBrush}" />

                            <Grid Grid.Row="2" Grid.ColumnSpan="2" ColumnSpacing="28">
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="1.1*" />
                                    <ColumnDefinition Width="0.9*" />
                                </Grid.ColumnDefinitions>

                                <StackPanel Grid.Column="0" Spacing="18">
                                    <StackPanel Spacing="8">
                                        <TextBlock Text="备注" FontSize="16" FontWeight="SemiBold" />
                                        <TextBox x:Name="NoteText" AcceptsReturn="False" MinHeight="96"
                                                 MaxLength="500" TextWrapping="Wrap"
                                                 PlaceholderText="写下这个文件夹的用途、状态或其他说明…" />
                                        <TextBlock Text="备注绑定此文件夹，清空内容后保存即可删除。"
                                                   FontSize="11" TextWrapping="Wrap"
                                                   Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                    </StackPanel>

                                    <StackPanel Spacing="8">
                                        <TextBlock Text="显示位置" FontSize="16" FontWeight="SemiBold" />
                                        <CheckBox x:Name="InfoTipOption" Content="鼠标悬停提示（InfoTip）" />
                                        <CheckBox x:Name="CommentColumnOption" Content="资源管理器中的“备注”列" />
                                        <CheckBox x:Name="PropertiesOption" Content="文件夹属性中的备注页" />
                                        <TextBlock Text="备注列需要开启悬停提示；属性页可以独立控制。"
                                                   FontSize="11" TextWrapping="Wrap"
                                                   Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                    </StackPanel>

                                    <TextBlock x:Name="StatusText" FontSize="11" TextWrapping="Wrap"
                                               Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                </StackPanel>

                                <StackPanel Grid.Column="1" Spacing="10">
                                    <StackPanel Spacing="2">
                                        <TextBlock Text="实时预览" FontSize="16" FontWeight="SemiBold" />
                                        <TextBlock Text="根据当前输入和开关实时更新。" FontSize="11"
                                                   Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                    </StackPanel>

                                    <Border Padding="14" CornerRadius="8" BorderThickness="1"
                                            BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
                                            Background="{ThemeResource CardBackgroundFillColorDefaultBrush}">
                                        <StackPanel Spacing="8">
                                            <TextBlock Text="资源管理器 · 备注列" FontSize="11" FontWeight="SemiBold"
                                                       Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                            <Grid ColumnSpacing="10">
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width="1.15*" />
                                                    <ColumnDefinition Width="0.85*" />
                                                </Grid.ColumnDefinitions>
                                                <Grid.RowDefinitions>
                                                    <RowDefinition Height="Auto" />
                                                    <RowDefinition Height="Auto" />
                                                </Grid.RowDefinitions>
                                                <TextBlock Text="名称" FontSize="11" FontWeight="SemiBold" />
                                                <TextBlock Grid.Column="1" Text="备注" FontSize="11" FontWeight="SemiBold" />
                                                <TextBlock x:Name="PreviewFolderName" Grid.Row="1"
                                                           TextTrimming="CharacterEllipsis" />
                                                <TextBlock x:Name="DetailsNote" Grid.Row="1" Grid.Column="1"
                                                           TextWrapping="Wrap" MaxLines="3" />
                                            </Grid>
                                        </StackPanel>
                                    </Border>

                                    <Border Padding="14" CornerRadius="8" BorderThickness="1"
                                            BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
                                            Background="{ThemeResource CardBackgroundFillColorDefaultBrush}">
                                        <StackPanel Spacing="7">
                                            <TextBlock Text="鼠标悬停提示" FontSize="11" FontWeight="SemiBold"
                                                       Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                            <TextBlock x:Name="InfoTipText" TextWrapping="Wrap" MaxLines="5" />
                                        </StackPanel>
                                    </Border>
                                    <Button x:Name="OpenPropertiesButton" Content="打开属性" MinWidth="96"
                                            HorizontalAlignment="Right" />
                                </StackPanel>
                            </Grid>
                        </Grid>
                    </ScrollViewer>

                    <Border Grid.Row="2" Padding="20,10" BorderThickness="0,1,0,0"
                            BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
                            Background="{ThemeResource CardBackgroundFillColorDefaultBrush}">
                        <Grid ColumnSpacing="12">
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="*" />
                                <ColumnDefinition Width="Auto" />
                                <ColumnDefinition Width="Auto" />
                            </Grid.ColumnDefinitions>
                            <TextBlock Text="保存后立即应用到资源管理器。" FontSize="11"
                                       VerticalAlignment="Center" TextWrapping="Wrap"
                                       Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                            <Button x:Name="CancelButton" Grid.Column="1" Content="关闭" MinWidth="86" />
                            <Button x:Name="SaveButton" Grid.Column="2" Content="保存备注" MinWidth="108"
                                    Style="{StaticResource AccentButtonStyle}" />
                        </Grid>
                    </Border>
                </Grid>
                """);

            T Find<T>(string name) where T : class => (T)_root.FindName(name);
            _note = Find<TextBox>("NoteText");
            _infoTipOption = Find<CheckBox>("InfoTipOption");
            _commentColumnOption = Find<CheckBox>("CommentColumnOption");
            _propertiesOption = Find<CheckBox>("PropertiesOption");
            _openPropertiesButton = Find<Button>("OpenPropertiesButton");
            _detailsNote = Find<TextBlock>("DetailsNote");
            _previewFolderName = Find<TextBlock>("PreviewFolderName");
            _infoTipText = Find<TextBlock>("InfoTipText");
            _status = Find<TextBlock>("StatusText");
            _saveButton = Find<Button>("SaveButton");

            Find<TextBlock>("TargetName").Text = _folderName;
            Find<TextBlock>("TargetPath").Text = _folderPath;
            Find<TextBlock>("PreviewFolderName").Text = _folderName;

            bool noteLoaded = global::Program.TryReadFolderInfoTip(_folderPath, out string current, out string readError);
            _note.Text = noteLoaded ? current : string.Empty;
            bool hasNote = noteLoaded && !string.IsNullOrWhiteSpace(current);
            bool showCommentColumn = hasNote;
            bool showInfoTip = hasNote;
            bool showPropertyPage = hasNote;
            string modesError = string.Empty;
            bool modesLoaded = noteLoaded && global::Program.TryReadFolderNoteDisplayModes(
                _folderPath, hasNote, out showCommentColumn, out showInfoTip,
                out showPropertyPage, out modesError);
            if (showInfoTip && global::Program.TryReadFolderNoteColumnPreference(_folderPath, out bool savedColumnChoice))
                showCommentColumn = savedColumnChoice;
            showCommentColumn = showInfoTip && showCommentColumn;
            bool loaded = noteLoaded && modesLoaded;
            _loadedShowCommentColumn = showCommentColumn;
            _infoTipOption.IsChecked = showInfoTip;
            _infoTipOption.IsEnabled = loaded;
            _commentColumnOption.IsChecked = showCommentColumn;
            _commentColumnOption.IsEnabled = loaded && showInfoTip;
            _propertiesOption.IsChecked = showPropertyPage;
            _propertiesOption.IsEnabled = loaded;
            _openPropertiesButton.IsEnabled = loaded && Directory.Exists(_folderPath);
            _saveButton.IsEnabled = loaded;
            _status.Text = loaded
                ? (string.IsNullOrWhiteSpace(current)
                    ? "当前文件夹还没有备注。输入备注，并分别选择悬停提示、备注列和属性页。"
                    : "已读取现有备注。悬停提示、备注列和属性页可以分别控制。")
                : (noteLoaded ? modesError : readError) + " 为避免覆盖旧值，保存按钮已禁用。";
            UpdatePreview();

            Content = _root;
            AppTheme.ApplyToWindow(this, AppTheme.Current);
            WindowIcon.Apply(this, Find<Image>("TitleBarIcon"));
            WindowTitleBar.Apply(this, Find<Grid>("TitleBar"));
            if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsMaximizable = false;
            ResizeAndCenter();
            AppWindow.Closing += (_, e) => { if (_saving) e.Cancel = true; };

            _note.TextChanged += (_, _) => UpdatePreview();
            _infoTipOption.Checked += (_, _) => UpdateDisplayOptionState();
            _infoTipOption.Unchecked += (_, _) =>
            {
                _commentColumnOption.IsChecked = false;
                UpdateDisplayOptionState();
            };
            _commentColumnOption.Checked += (_, _) => UpdatePreview();
            _commentColumnOption.Unchecked += (_, _) => UpdatePreview();
            _openPropertiesButton.Click += async (_, _) => await OpenFolderPropertiesAsync();
            Find<Button>("CancelButton").Click += (_, _) => Close();
            _saveButton.Click += async (_, _) => await SaveNoteAsync();
        }

        private void UpdatePreview()
        {
            string value = NormalizeForPreview(_note.Text);
            string text = value.Length == 0 ? "备注内容将在这里显示。" : value;
            string infoTipText = value.Length == 0 ? "备注内容将在这里显示。" : "备注: " + value;
            bool showInfoTip = _infoTipOption.IsChecked == true;
            bool showCommentColumn = showInfoTip && _commentColumnOption.IsChecked == true;
            _previewFolderName.Text = _folderName;
            _detailsNote.Text = showCommentColumn
                ? text
                : "备注列已隐藏（备注内容仍保留）。";
            _infoTipText.Text = !showInfoTip
                ? "悬停提示已关闭。"
                : value.Length == 0 ? "尚未设置悬停备注。" : infoTipText;
        }

        private void UpdateDisplayOptionState()
        {
            bool showInfoTip = _infoTipOption.IsChecked == true;
            _commentColumnOption.IsEnabled = showInfoTip;
            if (!_commentColumnOption.IsEnabled)
                _commentColumnOption.IsChecked = false;
            UpdatePreview();
        }

        private async System.Threading.Tasks.Task OpenFolderPropertiesAsync()
        {
            if (FolderProperties.TryOpenDetails(_folderPath, out string error))
            {
                _status.Text = "已打开文件夹属性窗口。请查看“详细信息”页中的备注；如果系统没有显示该字段，说明当前 Windows 属性页不提供文件夹备注。";
                return;
            }

            var dialog = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = "无法打开属性窗口",
                Content = error,
                CloseButtonText = "知道了",
                DefaultButton = ContentDialogButton.Close
            };
            await dialog.ShowAsync();
        }

        private async System.Threading.Tasks.Task SaveNoteAsync()
        {
            _saving = true;
            _saveButton.IsEnabled = false;
            try
            {
                string value = NormalizeForPreview(_note.Text);
                bool showInfoTip = _infoTipOption.IsChecked == true;
                bool showCommentColumn = showInfoTip && _commentColumnOption.IsChecked == true;
                bool showPropertyPage = _propertiesOption.IsChecked == true;
                bool commentColumnChanged = showCommentColumn != _loadedShowCommentColumn;
                // The native/file save is synchronous.
                // Keeping them on the WinUI dispatcher made the whole window stop painting until
                // Windows finished the shell update. Run the complete native/file save off-thread.
                _status.Text = "正在保存备注…";
                var save = await System.Threading.Tasks.Task.Run(() =>
                {
                    bool succeeded = global::Program.TrySaveFolderNoteDisplayModes(
                        _folderPath, value, showCommentColumn, showInfoTip, showPropertyPage,
                        out string error);
                    return (Succeeded: succeeded, Error: error);
                });
                if (!save.Succeeded)
                {
                    _status.Text = "备注保存失败。";
                    var saveFailure = new ContentDialog
                    {
                        XamlRoot = _root.XamlRoot,
                        Title = "保存失败",
                        Content = save.Error,
                        CloseButtonText = "知道了",
                        DefaultButton = ContentDialogButton.Close
                    };
                    await saveFailure.ShowAsync();
                    return;
                }

                var result = commentColumnChanged
                    ? await ExplorerCommentColumn.SetVisibleForItemAsync(_folderPath, showCommentColumn)
                    : new ExplorerCommentColumn.ApplyResult { Succeeded = true };
                if (!result.Succeeded)
                {
                    _status.Text = (value.Length == 0 ? "备注内容已清除" : "备注内容已保存")
                        + "，但资源管理器列设置失败：" + result.Error;
                    var columnFailure = new ContentDialog
                    {
                        XamlRoot = _root.XamlRoot,
                        Title = "备注已保存，列设置失败",
                        Content = (value.Length == 0 ? "备注内容已清除" : "备注内容已写入文件夹")
                            + "，但“备注”列没有成功切换。"
                            + Environment.NewLine + Environment.NewLine + result.Error
                            + Environment.NewLine + Environment.NewLine
                            + "请确认目标文件夹的父目录可在资源管理器中打开，然后重试。",
                        CloseButtonText = "知道了",
                        DefaultButton = ContentDialogButton.Close
                    };
                    await columnFailure.ShowAsync();
                    return;
                }

                if (commentColumnChanged)
                    global::Program.SaveFolderNoteColumnPreference(_folderPath, showCommentColumn);
                _loadedShowCommentColumn = showCommentColumn;
                string noteStatus = value.Length == 0 ? "备注内容已清除" : "备注已保存";
                string message = noteStatus + "。";
                message += showInfoTip
                    ? " 悬停提示已开启。"
                    : " 悬停提示已关闭。";
                message += showCommentColumn
                    ? " 所在目录的“备注”列已显示。"
                    : " 所在目录的“备注”列已隐藏。";
                message += showPropertyPage
                    ? " 文件夹属性中的“备注”页已开启。"
                    : " 文件夹属性中的“备注”页已关闭。";
                if (result.Warning.Length > 0)
                    message += Environment.NewLine + "部分重复打开的视图未能更新：" + result.Warning;
                message += Environment.NewLine
                    + "请在资源管理器详细信息视图中检查；若单元格尚未刷新，可按 F5。";
                _status.Text = message;

                var success = new ContentDialog
                {
                    XamlRoot = _root.XamlRoot,
                    Title = "备注已保存",
                    Content = message,
                    CloseButtonText = "知道了",
                    DefaultButton = ContentDialogButton.Close
                };
                await success.ShowAsync();
            }
            finally
            {
                _saving = false;
                _saveButton.IsEnabled = true;
            }
        }

        private static string NormalizeForPreview(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        private void ResizeAndCenter()
        {
            double scale = Math.Max(1, GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0);
            int width = (int)(820 * scale), height = (int)(700 * scale);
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
        }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);
    }
}
