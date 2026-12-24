using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using FolderMarker.WinUI3.Services;

namespace FolderMarker.WinUI3.Pages
{
    public sealed partial class NotesPage : Page, IRefreshable
    {
        private List<FolderNoteSummary> _allItems = new List<FolderNoteSummary>();
        private bool _loading;

        public NotesPage()
        {
            InitializeComponent();
            Refresh();
        }

        public void Refresh()
        {
            if (_loading) return;
            _ = LoadAsync();
        }

        private async Task LoadAsync()
        {
            _loading = true;
            try
            {
                SummaryText.Text = "正在读取备注…";
                var items = await Task.Run(() =>
                {
                    global::Program.ReconcileFolderNotes();
                    return global::Program.ReadFolderNoteSummaries();
                });
                _allItems = items ?? new List<FolderNoteSummary>();
                ApplyFilter();
            }
            catch (Exception ex)
            {
                _allItems = new List<FolderNoteSummary>();
                NoteList.ItemsSource = null;
                EmptyText.Visibility = Visibility.Visible;
                SummaryText.Text = "读取备注失败：" + ex.Message;
            }
            finally
            {
                _loading = false;
                UpdateButtons();
            }
        }

        private void ApplyFilter()
        {
            string query = (SearchBox.Text ?? string.Empty).Trim();
            IEnumerable<FolderNoteSummary> items = _allItems;
            if (query.Length > 0)
            {
                items = items.Where(item =>
                    item.FolderName.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0
                    || item.FolderPath.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0
                    || item.Note.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
            }

            var visible = items.ToList();
            NoteList.ItemsSource = visible;
            EmptyText.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SummaryText.Text = query.Length == 0
                ? $"共 {_allItems.Count} 条备注"
                : $"显示 {visible.Count} / {_allItems.Count} 条备注";
            UpdateButtons();
        }

        private FolderNoteSummary SelectedItem => NoteList.SelectedItem as FolderNoteSummary;

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Refresh();
        }

        private void NoteList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            FolderNoteSummary item = SelectedItem;
            bool selected = item != null;
            OpenNoteButton.IsEnabled = selected && item.FolderExists;
            DeleteButton.IsEnabled = selected;
            OpenFolderButton.IsEnabled = selected && item.FolderExists;
        }

        private void OpenNote_Click(object sender, RoutedEventArgs e)
        {
            FolderNoteSummary item = SelectedItem;
            if (item == null) return;
            try
            {
                string exe = Path.Combine(AppContext.BaseDirectory, "FolderMarker.exe");
                var start = new ProcessStartInfo(exe) { UseShellExecute = false };
                start.ArgumentList.Add("note");
                start.ArgumentList.Add(item.FolderPath);
                Process process = Process.Start(start);
                if (process != null)
                {
                    process.EnableRaisingEvents = true;
                    process.Exited += (_, _) => DispatcherQueue.TryEnqueue(Refresh);
                }
            }
            catch (Exception ex)
            {
                _ = ShowDialogAsync("无法打开备注窗口", ex.Message);
            }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            FolderNoteSummary item = SelectedItem;
            if (item == null || !item.FolderExists) return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + item.FolderPath + "\"")
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                _ = ShowDialogAsync("无法打开文件夹", ex.Message);
            }
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            FolderNoteSummary item = SelectedItem;
            if (item == null) return;

            var confirm = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "删除文件夹备注",
                Content = $"确定删除“{item.FolderName}”的备注吗？这会关闭三个备注显示入口，并清理本地备注记录。",
                PrimaryButtonText = "删除",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };
            if (await Dialogs.ShowAsync(confirm) != ContentDialogResult.Primary) return;

            DeleteButton.IsEnabled = false;
            var deleteResult = await Task.Run(() => global::Program.TryRemoveFolderNote(item.FolderPath, out string error)
                ? (Succeeded: true, Error: string.Empty)
                : (Succeeded: false, Error: error));
            if (!deleteResult.Succeeded)
            {
                await ShowDialogAsync("删除失败", deleteResult.Error);
                UpdateButtons();
                return;
            }

            await LoadAsync();
        }

        private async Task ShowDialogAsync(string title, string content)
        {
            try
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = title,
                    Content = content,
                    CloseButtonText = "知道了"
                };
                await Dialogs.ShowAsync(dialog);
            }
            catch { }
        }
    }
}
