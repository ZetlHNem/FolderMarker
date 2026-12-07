# -*- coding: utf-8 -*-
"""按微软官方规则生成 target-based unplated 图标资源。

Win11 新版右键菜单的「应用父项」图标走 UWP/MSIX 的图标管线：
shell 按 target size (16/24/32/44/48...) 精确查找 altform-unplated 变体，
找不到就把 BackgroundColor="transparent" 解释成「用强调色」，
于是整个图标被镀成系统主题色（青 / 红 …）。

旧做法只有一个笼统的 logo.altform-unplated.png（无 TargetSize 限定符），
只覆盖任务栏，不覆盖右键菜单 —— 已由 makepri dump 证实 PRI 里没有 TARGETSIZE。

正确命名（微软文档 desktop-to-uwp-manual-conversion#optional-add-target-based-unplated-assets）：
    logo.png                                      <- manifest Square44x44Logo 指向它
    logo.targetsize-16_altform-unplated.png       <- 注意是裸名 logo，不是 logo.png
    logo.targetsize-24_altform-unplated.png
    ...
生成后由 build_msix.ps1 的 makepri new 索引出 TargetSize + AlternateForm 复合限定符。

【踩坑 2026-11-24】曾经写成 logo.png.targetsize-N_...，makepri 会把 qualifier
接到 "logo.png" 后面，索引成错误的 NamedResource "logo.png.png"，
导致 shell 查 logo.png 的 unplated targetsize 变体时找不到 → 依旧镀强调色。
正确写法是去掉 .png 扩展名后接 qualifier（makepri dump 实测验证）。
"""
from PIL import Image

# 【2026-11-24 实测结论】任务栏和右键菜单 flyout 都取 unplated 变体，但**档位不同**：
#   任务栏按钮  → targetsize-24
#   菜单父项图标 → targetsize-16
#（做法：给每档尺寸染不同颜色，重编注册后截屏读色，见 memory 2026-11-24）
# 因此这里按档位分流，实现「任务栏=圆角深色底应用图标、菜单=去底白文件夹」：
#   小档(16/20)  ← logo-menu.png（去底白文件夹，给菜单）
#   大档(24+)    ← logo.png（圆角深色底应用图标，给任务栏/开始菜单）
SRC_APP = "packaging/Assets/logo.png"
SRC_MENU = "packaging/Assets/logo-menu.png"
OUTDIR = "packaging/Assets"
SMALL_SIZES = [16, 20]          # 右键菜单父项用这两档
SIZES = [16, 20, 24, 28, 32, 40, 44, 48, 56, 64, 96, 256]


def main():
    master_app = Image.open(SRC_APP).convert("RGBA")
    master_menu = Image.open(SRC_MENU).convert("RGBA")
    # 先清理旧的错误命名（logo.png.targetsize-* 会被 makepri 索引成 logo.png.png）
    import glob, os
    for old in glob.glob("%s/logo.png.targetsize-*.png" % OUTDIR):
        os.remove(old)
        print("removed old:", os.path.basename(old))
    for s in SIZES:
        master = master_menu if s in SMALL_SIZES else master_app
        im = master if master.size == (s, s) else master.resize((s, s), Image.LANCZOS)
        # 深色主题 / 任务栏用的 unplated
        name = "logo.targetsize-%d_altform-unplated.png" % s
        im.save("%s/%s" % (OUTDIR, name))
        print(name)
        # 浅色主题用的 lightunplated：GitHub issue #1077 明确指出 Explorer 在
        # 浅色主题 (AppsUseLightTheme=1) 下找的是 altform-lightunplated，
        # 缺它就会 fallback 到 plated 并镀强调色。当前系统正是浅色主题。
        name2 = "logo.targetsize-%d_altform-lightunplated.png" % s
        im.save("%s/%s" % (OUTDIR, name2))
        print(name2)
    # 无 targetsize 的兜底变体：给应用图标（任务栏是更显眼的面）
    master_app.save("%s/logo.altform-unplated.png" % OUTDIR)
    master_app.save("%s/logo.altform-lightunplated.png" % OUTDIR)


if __name__ == "__main__":
    main()
