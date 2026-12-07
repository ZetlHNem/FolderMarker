#if FM_WINUI3
using System.Collections.Generic;

// 托盘菜单的数据模型：经典 Win32 菜单和 WinUI 3 MenuFlyout 共用一份定义，
// 保证两条路径（WinUI 正常 / 回退原生）命令 id 与顺序完全一致。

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
