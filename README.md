# 文件夹标记 · FolderMarker

![FolderMarker banner](docs/banner.png)

**让文件夹，一眼有别。** 颜色标记、自定义图标、共享盘同步——一个为 Windows 资源管理器打造的文件夹管理助手。

当前版本 `3.0.0`（WinUI 3 重写版），x64 自包含 .NET 8 应用。

---

## 功能

- **7 种预设颜色**：红 / 橙 / 黄 / 绿 / 蓝 / 紫 / 灰，右键即标
- **自定义颜色**：取色面板、RGB 调节、HEX 输入、预设与最近颜色
- **自定义图标**：支持 ICO / PNG / JPG，多选文件夹一次应用
- **内容预览**：颜色图标可合成文件夹外壳与图片/视频内容预览
- **还原**：清除标记、恢复上次颜色、一键清除全部标记
- **共享盘同步**：通过共享 INI 在 NAS / SMB 目录间同步标记与自定义图标
- **后台守护**：缓存恢复、内容变化检测、自动规则、副本清理
- **管理窗口**：8 个页面，清单搜索、批量选择、单行预览、日志排查
- **系统集成**：新版 / 经典右键菜单、托盘、开机启动、开始菜单快捷方式
- **外观**：深浅主题、窗口材质、托盘与菜单图标三套样式（彩色 / 白色 / 黑色）

## 快速开始

### 安装

从 [Releases](https://github.com/ZetlHNem/FolderMarker/releases) 下载 `FolderMarker-setup-3.0.0.exe`，双击运行。

- 仅当前用户安装，路径固定为 `%LOCALAPPDATA%\Programs\FolderMarker`
- 正常安装无需管理员权限（`asInvoker`）
- 默认不创建桌面快捷方式

### 日常使用

在资源管理器中右键文件夹：

- **颜色** → 选预设色 / 自定义颜色 / 恢复上次颜色
- **自定义图标** → 选图片应用
- **清除标记** → 恢复标记前的图标
- **管理** → 打开管理窗口

Windows 11 新版菜单由原生扩展提供；经典菜单在「显示更多选项」中。

## 文档

| 文档 | 内容 |
| --- | --- |
| [功能与逻辑说明](docs/功能与逻辑说明.md) | 功能、使用、运行逻辑、数据格式、权限、验证结果与已知边界（以当前代码为准） |
| [项目目录说明](docs/项目目录说明.md) | 各目录 / 源码 / 关键文件的用途，从哪里开始找 |
| [自定义图标](docs/custom-icons.md) | 导入、格式限制、应用与恢复 |
| [嵌入图标同步](docs/embedded-icon-sync.md) | 共享盘 INI 嵌入载荷、编码、压缩与校验 |
| [README-3.0.md](README-3.0.md) | 迁移过程与历史修复记录（早期状态不代表当前实现） |

旧版 WPF 2.4.9 保留在 [`legacy/2.4.9-wpf`](../../tree/legacy/2.4.9-wpf) 分支（已移除在线更新功能）。

## 目录结构

```text
FolderMarker/
├─ Services/     应用服务：设置接口、通知、图标处理、安装与卸载
├─ src/          核心引擎、原生右键菜单扩展、原生卸载入口
│  ├─ core/      标记 / 恢复 / 缓存 / 巡检 / 共享扫描 / 托盘
│  ├─ shell/     原生菜单扩展（编译为 FolderMarker.Shell.dll）
│  └─ uninstaller/  独立 Uninstall.exe
├─ ui/           WinUI 窗口、管理页面、主题与动画
├─ icons/        程序 / 托盘 / 菜单 / 侧栏图标与源素材
├─ packaging/    菜单包清单、包图标、安装卡图片
├─ tools/        编译工具、构建脚本、测试与设计辅助
├─ docs/         功能、目录与专项说明
├─ dist/         安装包与菜单扩展包（发布输出）
└─ verify_shots/ 界面截图与设计验证记录
```

程序安装位置 `%LOCALAPPDATA%\Programs\FolderMarker`，用户数据位置 `%LOCALAPPDATA%\FolderMarker`，两者与源码目录分离。详见 [项目目录说明](docs/项目目录说明.md)。

## 构建

需要 Windows + .NET 8 SDK（项目自带 `tools/dotnet`）、zig（`tools/zig`）、Windows SDK 构建工具（`tools/sdktools`）。

```powershell
# 完整构建：主程序 + 卸载入口 → 资源整理 → 菜单扩展与 MSIX 签名 → 安装包
powershell -NoProfile -ExecutionPolicy Bypass -File .\build_all.ps1

# 只编译主程序
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\build.ps1

# 只构建菜单扩展包
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\build-shell.ps1
```

产物：`dist/FolderMarker-setup-v3.0.0.exe`、`dist/FolderMarkerShell.msix`。构建本身不会安装或注册程序。

## 已知边界

- 共享盘跨机同时修改没有分布式锁，不是跨机事务
- 真实 SMB/NAS 双机同步、最新安装链路的无人值守流程仍需按 [验收清单](docs/功能与逻辑说明.md#22-备份与人工验收清单) 实测
- 部分界面提示文字仍是历史版本遗留，现状以 [功能与逻辑说明](docs/功能与逻辑说明.md) 为准

## 许可

[MIT](LICENSE) © 2026 ZetlHNem
