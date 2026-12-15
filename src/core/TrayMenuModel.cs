#if FM_WINUI3
using System.Collections.Generic;

// WinUI 托盘菜单模型：命令编号与显示时捕获的文件夹快照配对。
internal sealed class TrayMenuItem
{
    public string Text = "";
    public int CommandId;
    public string Glyph;                  // Segoe Fluent Icons 字形
    public bool Enabled = true;
    public bool IsSeparator;
    public List<TrayMenuItem> Children;   // 非空 => 子菜单

    public static TrayMenuItem Sep()
    {
        return new TrayMenuItem { IsSeparator = true };
    }

    public static TrayMenuItem Item(string text, int cmd, string glyph)
    {
        return new TrayMenuItem { Text = text, CommandId = cmd, Glyph = glyph };
    }
}
#endif
