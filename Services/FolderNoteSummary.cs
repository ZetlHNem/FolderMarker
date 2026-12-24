using System;
using System.IO;

namespace FolderMarker.WinUI3.Services
{
    /// <summary>本地备注记录给管理页使用的轻量视图模型。</summary>
    public sealed class FolderNoteSummary
    {
        public string FolderPath { get; set; } = string.Empty;
        public string FolderName { get; set; } = string.Empty;
        public string Note { get; set; } = string.Empty;
        public bool FolderExists { get; set; }
        public bool ShowInfoTip { get; set; }
        public bool ShowCommentColumn { get; set; }
        public bool ShowPropertyPage { get; set; }

        public string DisplayModesText
        {
            get
            {
                var modes = new System.Collections.Generic.List<string>();
                if (ShowInfoTip) modes.Add("悬停提示");
                if (ShowCommentColumn) modes.Add("备注列");
                if (ShowPropertyPage) modes.Add("属性备注页");
                return modes.Count == 0 ? "未启用显示" : string.Join(" · ", modes);
            }
        }

        public string StatusText => FolderExists ? "文件夹存在" : "文件夹不存在";
    }
}
