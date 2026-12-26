<div align="center">

# 文件夹标记 · FolderMarker

![version](https://img.shields.io/badge/version-3.3.2-blue)
![platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6)
![.NET](https://img.shields.io/badge/.NET-8.0%20self--contained-512BD4)
![ui](https://img.shields.io/badge/UI-WinUI%203-0078D4)

**让文件夹，一眼有别。** 给 Windows 文件夹加一个「文件夹标记」右键菜单，用 7 种颜色快速分类与识别，还支持自定义图标与共享盘同步，打造更清晰有序的工作空间。

| 多种颜色 | 快速操作 | 右键菜单 | 现代界面 |
|:---:|:---:|:---:|:---:|
| 一键标记 | 高效管理 | 随时使用 | WinUI 3 |

</div>

<img src="docs/banner.png" alt="文件夹标记界面展示" width="100%">

## v3.3.2 资源管理器恢复与备注管理优化

- 安装和注册 Shell 扩展时，资源管理器窗口会在后台恢复，不抢占前台，并保留原来的位置、大小和窗口状态。
- 安装失败或注册流程中断时也会恢复资源管理器，避免桌面停留在无外壳状态；重复启动资源管理器的情况已收敛。
- 备注管理页改成与标记清单一致的表格布局，统一表头、内容列宽和行高，文件夹名称左侧使用对应的文件夹图标。
## v3.3.0 文件夹备注

**文件夹备注功能正式加入。** 右键文件夹选择「添加备注」，可以保存一条与文件夹绑定的备注，并选择它出现的位置。

- 支持三种显示入口：鼠标悬停提示、资源管理器「备注」列、文件夹属性中的备注页。
- 悬停提示和「备注」列共用同一条备注内容；关闭悬停提示时备注列会自动隐藏，属性页可以独立控制。
- 新增备注管理页，可以搜索、打开和清理已保存的文件夹备注。
- 备注窗口提供实时预览，保存和清除备注时保留现有文件夹图标、标记和其他属性。
- 右键菜单新增纸张加笔图标的「添加备注」入口，和现有颜色、自定义图标、清除标记、管理入口保持一致。

## v3.2.2 新版本提示

- 管理窗口检测到新版后，在标题栏下方显示淡绿色提示条，展示最新版本并可立即更新或关闭提示。
- 启动时自动检查在后台运行，不再弹确认框打断操作；手动检查仍保留确认步骤。

## v3.2.1 共享盘同步与图标修复

**颜色同步，样式各自选择。** 比如把共享盘的「项目资料」标成红色，你可以用 Win10 竖版，同事可以用 Win11 横版或 macOS 风格。各台电脑更新到 v3.2.1 并配置共享盘同步后，切换样式只更新本机图标，避免反复改写共享标记。

- **自定义图片图标保持原样。** 同步后，各台电脑显示同一张图标，无需分别导入原图。
- 图标被占用时保留旧图，解除占用后巡检会重试。缓存损坏时会尝试重建，刷新失败时会提示。
- 反复重建自定义颜色的空文件夹不再累加修改时间。关闭「内容变化自动跟随」后，重启也会保留这个选择，仍可手动重建。

## 三款文件夹样式

在 **管理台 → 外观 → 文件夹样式** 选择喜欢的外形。已有颜色标记会随之刷新，自己导入的图片图标保持原样。

| Win10 | Win11（默认） | macOS 风格 |
|:---:|:---:|:---:|
| <img src="docs/folder-win10.png" width="96" alt="Win10 竖版文件夹"> | <img src="docs/folder-win11.png" width="96" alt="Win11 横版文件夹"> | <img src="docs/folder-macos.png" width="96" alt="macOS 风格圆角文件夹"> |
| 大图标叠放最多两份文件预览和一个子文件夹 | 保留 Windows 的照片、视频预览 | 空文件夹合拢，有内容时露出一条白色纸边 |

支持快速连续切换。切回 Win11 时，资源管理器的小图标、列表与详细信息视图也会更新。

## 亮点

- **文件夹备注**：右键添加备注，可在悬停提示、资源管理器备注列和文件夹属性页中选择显示位置，并在管理台集中管理
- **文件夹外观** 支持 Win10、Win11 和 macOS 风格，预设色和自定义颜色都能搭配使用
- **即时生效**：点完不到半秒变色，已打开的窗口也会重绘；不弹窗、不闪命令行
- **Win11 内容预览** 只为文件夹外壳着色，保留照片与视频缩略图
- **颜色自由**：7 种预设色 + 取色面板 / RGB / HEX 自定义色，还能一键「恢复上次颜色」
- **自定义图标**：ICO / PNG / JPG，多选文件夹一次应用，图标库按内容哈希独立保存
- **自动跟随**：守护进程开机自启，内容变化自动重画；跨电脑 / 网络共享盘同步标记与图标
- **管理台**：Win11 设置页风格界面，9 个页面，批量改色、搜索筛选、共享盘同步、日志一目了然
- **图标样式**：托盘与菜单图标支持彩色 / 白色 / 黑色三套，外观页随时切换

## 安装

从 [最新发布页](https://github.com/ZetlHNem/FolderMarker/releases/latest) 下载对应版本的 `FolderMarker-setup-v*.exe`，双击运行。

- 仅当前用户安装，路径固定为 `%LOCALAPPDATA%\Programs\FolderMarker`，安装主程序无需管理员权限；部分 Windows 11 版本注册新版右键菜单时会请求管理员授权
- 数据目录为 `%LOCALAPPDATA%\FolderMarker`，升级覆盖安装会保留设置、标记清单和图标库
- 卸载：安装目录下的 `Uninstall.exe`，或「设置 → 应用 → 已安装的应用」

## 使用

在资源管理器里**右键选中一个文件夹** → 第一层菜单「文件夹标记」→ 挑颜色（红/橙/黄/绿/蓝/紫/灰）、自定义颜色、自定义图标、「添加备注」或「清除标记」。

点完不到半秒生效，已打开的窗口也会重绘，不弹窗、不闪命令行。

右键 →「文件夹标记 → 管理…」打开管理台：**常规、标记清单、守护进程、共享盘同步、日志、外观、设置、关于**。清单支持搜索、筛选、批量改色、单行预览、拖入即标；行预览与批量勾选是两套独立状态。

部分操作会调整文件夹的修改时间以刷新资源管理器缩略图。

## 命令行

程序在 `%LOCALAPPDATA%\Programs\FolderMarker\FolderMarker.exe`，支持命令调用：

| 命令 | 作用 |
|---|---|
| `set <颜色> "<文件夹>"` | 标记/换色，颜色：`red orange yellow green blue purple gray` |
| `set c3a7bd0 "<文件夹>"` | 自定义颜色（`c` + 6 位 RGB） |
| `clear none "<文件夹>"` | 清除标记，还原属性/时间戳/原有图标 |
| `undo` | 恢复上次颜色 |
| `pick none "<文件夹>"` | 打开取色器 |
| `refresh none` / `refresh none force` | 巡检一次 / 强制全部重画。有项目刷新失败或无法访问时返回退出码 `6` |
| `import "<共享盘根>"` | 导入别的电脑标好的文件夹并生成本机缓存 |
| `watch` | 在常驻应用内启动守护线程（内容变化检测、缓存维护） |
| `tray` | 常驻托盘（快速入口、暂停/恢复巡检、退出） |
| `selftest` | 回归自检 |
| `update` / `update install` | 检查 / 下载并安装新版本 |
| `note "<文件夹>"` | 打开指定文件夹的备注窗口 |

管理程序另有 `setup`、`uninstall`、`boot`、`show`、`ui` 等入口。完整参数与行为见 [功能与逻辑说明](docs/功能与逻辑说明.md#17-命令行入口)。

## 构建

clone 后只需一个脚本，全自动：

```powershell
git clone https://github.com/ZetlHNem/FolderMarker.git
cd FolderMarker
powershell -NoProfile -ExecutionPolicy Bypass -File .\build_all.ps1
```

`build_all.ps1` 会自动完成：

1. 编译 WinUI 3 主程序与独立卸载入口 `Uninstall.exe`
2. 整理运行资源，裁剪多余语言目录
3. 编译原生 COM DLL（`FolderMarker.Shell.dll`）、打包并签名 `dist\FolderMarkerShell.msix`
4. 检测到 Inno Setup 7 时，自动打 `dist\FolderMarker-setup-v3.3.2.exe`；没装则跳过安装包，其余照常完成

**前置条件**：Windows + .NET 8 SDK（项目自带 `tools\dotnet`）、zig（`tools\zig`）、Windows SDK 构建工具（`tools\sdktools`）。Inno Setup 7 只影响最后的安装包步骤。

手动分步：

```powershell
.\tools\build.ps1           # 只编译主程序
.\tools\build-shell.ps1     # 只构建菜单扩展包
.\tools\build-uninstaller.ps1  # 只编译卸载入口
```

自签名证书 `CN=FolderMarker` 对应的私钥 `build\FolderMarker.pfx` **绝不入版本库**。换证书后要同步更新 `FolderMarker.iss` 里 `RemoveShellExtension` 的指纹。

## 项目结构

```
FolderMarker/
├─ Services/       应用服务：设置接口、通知、图标处理、安装与卸载
├─ src/
│  ├─ core/        核心引擎：标记 / 恢复 / 缓存 / 巡检 / 共享扫描 / 托盘 / 命令
│  ├─ shell/       右键菜单 COM 扩展（shell_native.c / shell.manifest）
│  └─ uninstaller/ 独立 Uninstall.exe
├─ ui/             WinUI 窗口、管理页面、主题与动画
├─ icons/          程序 / 托盘 / 菜单 / 侧栏图标与源素材
├─ packaging/      sparse 包清单 + 包图标 + 安装卡图片
├─ tools/          编译工具、构建脚本、测试与设计辅助
├─ docs/           功能、目录与专项说明
├─ dist/           安装包与菜单扩展包（发布输出）
└─ verify_shots/   界面截图与设计验证记录
```

程序安装位置 `%LOCALAPPDATA%\Programs\FolderMarker`，用户数据位置 `%LOCALAPPDATA%\FolderMarker`，两者与源码目录分离。详见 [项目目录说明](docs/项目目录说明.md)。

## 实现要点

- **为什么不用自己写 desktop.ini**：实测直接写 ini 加各种通知 API 都不变色——资源管理器按文件夹缓存外观，连 F5 都不重读。只有 `SHGetSetFolderCustomSettings(FCSM_ICONFILE, FCS_FORCEWRITE)` 能强制刷新，这是唯一让已打开窗口立刻重绘的入口。
- **共享盘图标** 使用 `desktop.ini` 引用本机缓存，每台电脑根据颜色和本机样式生成图标。自定义图片标记会把 ICO 数据嵌入 `desktop.ini`，其他电脑校验后恢复到本地图标库和缓存，无需在共享目录另放 `.ico` 文件。
- **Win11 内容预览只染外壳**：从 `imageres.dll` 取壳做参照，逐像素分类壳与内容，只把壳的色相换成目标色；在共享盘或只读标记上刷新时，程序可以从媒体文件提取缩略图并在本机合成预览。
- **不留痕迹**：标记前记下时间戳和属性写进 `[FolderMarkerState]`，清除时整份还原；用户原有的 `InfoTip` / `IconArea_Image` 保留。
- **Win11 主菜单**：主菜单只加载带包身份的 `IExplorerCommand`，纯注册表写法一律被收进「显示更多选项」。所以用原生 COM + sparse MSIX 包，证书必须装进**本机**根存储。经典菜单由当前用户注册表提供，两者调用同一套业务入口。
- **图标样式**：托盘样式运行时热切换；快捷菜单样式切换时更新全部注册表图标路径，原生扩展每次弹菜单读取样式设置，颜色圆点始终保持彩色。
- **守护进程**：登录自启，按设置间隔巡检。关闭自动跟随后，启动时仍会检查并修补缺失或损坏的图标。`FileSystemWatcher` 让本地盘内容变化快速更新（轮询兜底网络盘）。共享盘根按 `roots.txt` 定期扫描。

## 已知限制

- 每个 Windows 用户都要装一次（程序在 `%LOCALAPPDATA%`，MSIX 是 per-user 注册）。
- 共享盘跨机同时修改没有分布式锁或冲突合并，不是跨机事务。
- 真实 SMB/NAS 双机同步、最新安装链路的无人值守流程仍需按 [验收清单](docs/功能与逻辑说明.md#22-备份与人工验收清单) 实测。
- Win11 内容预览是「第一个图片/视频」的缩略图快照，可能有延迟（可手动 `refresh none force`）。
- **日常只常驻一个 `FolderMarker.exe`**：托盘、WinUI 右键菜单、管理窗口和后台守护共用进程。关闭管理窗口不会停止守护；托盘「退出」只移除图标。要完全退出，先停止守护，再关掉管理窗口和托盘。请在「守护进程」页查看状态，不要按 PID 结束进程。
- 再次从开始菜单启动时，临时入口会通知现有实例并退出。资源管理器标色、取色、批量操作及安装更新等独立命令仍可能短暂出现额外进程。
- 通知只在管理窗口进程内，不是跨进程或 Windows 通知中心。
- 部分界面提示文字仍是历史版本遗留，现状以 [功能与逻辑说明](docs/功能与逻辑说明.md) 为准。

旧版 WPF 2.4.9（已移除在线更新）保留在 [`legacy/2.4.9-wpf`](../../tree/legacy/2.4.9-wpf) 分支。

## 第三方图标来源

- `icons/src/artist_palette_color.svg`：基于 [Microsoft Fluent Emoji](https://github.com/microsoft/fluentui-emoji) 的 Artist Palette，MIT License，Copyright (c) Microsoft Corporation。
- `icons/sidebar-fluent/`：Fluent 风格侧栏图标，保留 SVG 源文件。
- `icons/folder-styles/win10-native/` 使用 Windows 10 22H2 的文件夹图层与小图标。Windows 系统图标权利归 Microsoft 所有。

## 许可

本项目采用 [MIT License](LICENSE) © 2026 ZetlHNem。`tools\dotnet`、`tools\zig`、`tools\sdktools` 为第三方工具链，按其原许可分发，不入库、仅用于本地构建。
