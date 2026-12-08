# 文件夹标记 3.0（WinUI 3 版）

> 当前功能与逻辑请先阅读 [功能与逻辑说明](docs/功能与逻辑说明.md)（2026-12-07 核对）。本文件保留迁移与历史修复过程，早期页数、目录、功能和待办不代表最新状态。

> 状态：**开发中，未发布**。按约定，小修复不升版本、不发 Release；整体完成后一次性发布 v3.0.0，之后正常迭代。

## 安装后的目录布局（3.0 起和 2.x 不同）

2.x 把程序和数据装在同一个 `%LOCALAPPDATA%\FolderMarker` 里，结果是程序运行时（200 多个 DLL）+ 用户数据（设置、缓存、清单）全铺在一层。3.0 拆开了：

```
%LOCALAPPDATA%\Programs\FolderMarker\      ← 程序（卸载时整目录删除）
├─ FolderMarker.exe                       exe + .NET 8 / WinAppSDK 运行时（必须同目录）
├─ icons\                                 右键菜单用的 ico（menu.ico 为菜单专用图）
├─ resources\                             FolderMarker.cer / RegisterMenu.ps1
├─ Assets\                                sparse 包 flyout 头像
├─ ui\Pages\                              6 个页面的 xbf
├─ Microsoft.UI.Xaml\ runtimes\
└─ zh-CN\ zh-TW\ en-us\                   只有 3 个语言目录（原来 91 个）

%LOCALAPPDATA%\FolderMarker\               ← 数据（保持不变，兼容共享盘 desktop.ini）
├─ settings.ini
├─ marked.txt / roots.txt / rules.txt
├─ icons\                                 纯色 ico，desktop.ini 写的是这个路径
├─ cache\ custom\                         本机图标缓存 / 自定义图标合成
└─ undo\
```

- 数据目录**故意不变**：共享盘上已有的 `desktop.ini` 里写死了 `%LOCALAPPDATA%\FolderMarker\cache\...`，改路径等于让所有已标记文件夹掉图标。
- 程序目录里那 260 多个 DLL 搬不走：.NET 自包含发布要求运行时和 exe 同目录（`System.*.dll` 就在旁边）。能做的都做了——语言目录从 91 减到 3、pdb/createdump 清掉、证书和脚本收进 `resources\`。
- 升级安装会自动清掉旧目录里的程序文件（`*.dll` / `*.exe` / 语言目录等），只留数据。

## 和 2.x 的区别

- **界面**：真 WinUI 3（Windows App SDK 1.6）+ 原生 Mica + NavigationView，不再是 WPF 自绘仿制
- **架构**：核心引擎（原版 7452 行 C#）**直接编译进主 exe**，不再依赖外部 `FolderMarker.exe`
  - `Services/Engine.cs` 调 `global::Program.EngineMain(...)`，同进程执行
  - 数据目录仍是 `%LOCALAPPDATA%\FolderMarker`，兼容共享盘上已有的 `desktop.ini`
- **部署**：`WindowsPackageType=None`，普通 exe + Inno Setup，不强制 MSIX
- **托盘**：2.x 用 WinForms NotifyIcon，3.0 改成纯 Win32（`Shell_NotifyIcon` + `TrackPopupMenuEx`），
  菜单/气泡/Explorer 重启后自动重挂图标都与系统原生一致，不引入 WinForms

## 目录说明

| 路径 | 作用 |
|---|---|
| `src/core/` | 核心引擎（从 2.4.9 原样复制，UI 部分用 `FM_WPF`/`FM_WINUI3` 条件编译剥离） |
| `src/shell/` | 右键菜单 COM 扩展（C 源码，已改调 `FolderMarker3.exe`） |
| `App.xaml` `MainWindow.xaml` | WinUI 3 主窗口 |
| `ui/Pages/` | 六个页面（标记清单/守护进程/共享盘同步/日志/设置/关于） |
| `Services/Engine.cs` | 数据层，直连核心引擎 |
| `src/core/TrayWin32.cs` | 3.0 托盘：隐藏窗口 + 原生菜单 + 更新气泡 + 副本清理入口 |
| `src/core/UiBridge.cs` | 给 UI 用的 internal 门面（删缓存 ico / 删清单条目 / 去 `\\?\` 前缀） |
| `tools/dotnet/` | 独立 .NET 8 SDK（无需装 VS / 全局 SDK） |
| `tools/build.ps1` | 构建脚本（绕开无 VS 环境的 PRI 打包问题） |

## 构建

```powershell
cd FolderMarker
powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Clean
# 输出：bin\x64\Release\net8.0-windows10.0.19041.0\FolderMarker.exe
# 整个输出目录自带 .NET 8 运行时，可整体拷到别的机器运行
```

一键构建（含安装包）：`powershell -ExecutionPolicy Bypass -File build_all.ps1`

## 本机验证（需在无沙箱环境运行）

```powershell
cd FolderMarker
powershell -ExecutionPolicy Bypass -File verify.ps1
```

验证脚本会跑自检、检查版本、确认不依赖原版 exe；`-Shots` 会依次启动管理台并截 6 个页面到 `verify_shots\`。

## 构建状态（2026-11-23）

已就绪的产物：
- ✅ WinUI 3 主程序 `FolderMarker.exe`（自带 .NET 8 运行时）
- ✅ 原生 shell 扩展 `build\FolderMarker.Shell.dll`（191 KB，zig 编译，已嵌入 MSIX 清单）
- ✅ 签名 sparse 包 `dist\FolderMarkerShell.msix`（262 KB，复用 2.x 证书）
- ✅ **安装包 `dist\FolderMarker-setup-v3.0.0.exe`（47.9 MB，Inno Setup 7，已编译通过）**
- ✅ `FolderMarker.iss`：文件引用齐全，exe 名全部指向 3.0，版本号 3.0.0；解压阶段显示 WinUI 风格启动卡
- ✅ 工具链已内置到 `tools\`（dotnet / zig / sdktools / RegisterMenu.ps1）

一键重建：`powershell -ExecutionPolicy Bypass -File build_all.ps1`

### v3.0.0 安装包 bug 修复记录（2026-11-23 19:53 重打包）
- **症状**：安装后所有功能失效（管理台闪退、右键菜单无反应、标色不生效）
- **根因**：事件日志 `.NET Runtime 1023` —— exe 声明依赖 framework `Microsoft.NETCore.App 8.0.0`，但目标机系统只有 7.0.7 / 9.0.20，找不到 8.0。虽然安装包里拷了运行时到 `shared\`，但 apphost 不会去 exe 同级的 `shared\` 找
- **修复**：csproj 改 `SelfContained=true` + `RuntimeIdentifier=win-x64`，runtimeconfig 从 `framework` 变成 `includedFrameworks`，exe 自带运行时、不依赖系统安装。同步修正 build.ps1 / build_all.ps1 / verify.ps1 / iss 的输出路径（多了 `win-x64` 子目录）
- **重打包**：`dist\FolderMarker-setup-v3.0.0.exe`（48 MB，19:59）

### 功能全废的 bug 修复（20:10 重打包）
用户反馈"UI 没问题，但功能都用不了"——点按钮卡死 + 右键菜单没反应。三个根因：

1. **CLI 参数被忽略**：App.xaml.cs 用 XAML 自动生成的 Main，无条件开管理台窗口，完全不处理命令行。右键菜单调 `FolderMarker3.exe set red "path" quiet` 时只弹窗口不标色
   - 修复：新增 `ProgramEntry.Main`（`DISABLE_XAML_GENERATED_MAIN`），有参数走 `EngineMain` CLI 分支，无参数才启动 XAML GUI
2. **UI 线程假死**：Engine.RunEngine 同进程同步调 EngineMain，shell API 阻塞 UI 线程 → AppHang
   - 修复：改回"启动自己的 exe + 参数"模式（独立进程），既不卡 UI 又不需要第二个 exe 文件
3. **构建产物缺 icons**：只跑 build.ps1 不拷 icons 时 set 返回 rc=4
   - 修复：build_all.ps1 负责拷贝，最终安装包里 icons 齐全

验证：`dotnet FolderMarker.dll selftest` → **53 通过 / 0 失败**（2.x 的 57 项减去 4 项 WPF UI 断言）

### 语言目录清理（19:59）
- 安装目录原本铺了 80+ 个语言目录（`bg-BG`/`bn-IN`/…），每个 2 个 `.mui` 约 16KB，又乱又占空间
- build_all.ps1 加了清理步骤：只保留 `zh-CN` / `zh-TW` / `en-US` / `en-us`，其余语言代码格式的目录全删
- 输出目录从 91 个降到 15 个，安装包 50.7 → 48 MB。非中文系统下 WinUI 控件回退英文，功能不受影响

### 目录整理（20:33 重打包）
用户反馈"全部堆在了主目录"，根因两条：

1. **程序和数据同目录**：`DefaultDirName` 一直是 `{localappdata}\FolderMarker`，而这正好是数据目录 —— 装完 280 多个运行时文件铺在设置、缓存、标记清单中间
   - 修复：程序改到 `{localappdata}\Programs\FolderMarker`，数据目录不动；`UsePreviousAppDir=no` 强制升级也落新目录
   - 旧目录清理：[InstallDelete] 按扩展名清程序文件 + Pascal 枚举删语言目录（`az-Latn-AZ` 这类三段式通配符删不到）
2. **语言目录没干净**：上一版的正则 `^[a-zA-Z]{2,3}-[a-zA-Z]{2,4}$` 只匹配两段式，`az-Latn-AZ` / `sr-Cyrl-BA` / `ca-Es-VALENCIA` 全漏了（还剩 64 个）
   - 修复：csproj 里加 `MicrosoftWindowsAppSDKFilesExcluded`，在拷贝阶段就排除，不再"生成完再删"；输出从 91 个语言目录降到 3 个（zh-CN / zh-TW / en-us）
   - 顺带清掉 pdb、createdump.exe、测试日志

配套改动：
- `RegisterMenu.ps1` 增判 `InstallLocation` —— 版本没变但装到了新目录时，sparse 包还指着旧的 `FolderMarker.Shell.dll`，菜单会点了没反应
- 安装器不再自己比 ShellExtVer 跳过注册，统一交给脚本判断（版本 + 位置都一致才跳过，避免每次升级重启资源管理器）
- `[UninstallDelete]` 改为整个 `{app}` 清空 + 数据目录按白名单删；纯色 ico 同时装一份到数据目录（desktop.ini 指向那里），`Icon.cs` 优先读数据目录、程序目录兜底

### 点「启动守护」直接崩进程（23:16 重打包）
- **症状**：守护页点「启动守护」，管理台窗口整个消失；但守护进程其实起来了（`watch.pid` 有值、任务管理器里能看到 `FolderMarker3.exe watch`）
- **根因**：`DaemonPage.Start_Click` 原来用
  `DispatcherQueue.TryEnqueue(async () => { await Task.Delay(800); RefreshStatus(); })`
  等状态刷新。WinUI 3 的 `DispatcherQueue` **不给回调建立 `SynchronizationContext`**，`await Task.Delay` 之后的续体落在**线程池**上，`RefreshStatus()` 里写 `TextBlock.Text` 就是
  `COMException 0x8001010E (RPC_E_WRONG_THREAD)`；异常在 `async void` 里没人接管，CLR 直接把进程干掉。
  用 UIA `InvokePattern` 复现时更明显：事件本身就在非 UI 线程触发，续体跑偏后卡在 `btn.IsEnabled` 上
- **修复**：
  - `RefreshStatus()` 开头加 `DispatcherQueue.HasThreadAccess` 判断，不是 UI 线程就整块 `TryEnqueue` 回 UI —— 所有调用点统一兜底
  - `Start_Click` 改成「`Task.Run` 起进程 + 轮询 `watch.pid`，结束后 `TryEnqueue` 回 UI 改按钮和状态」，完全不依赖 `await` 的上下文；顺带加连点保护（按钮禁用期间不会起第二个守护）
- **验证**：UIA 定位按钮 + `mouse_event` 真实点击 → 4 秒后窗口 `HasExited=False`，`watch.pid` 换成新 PID，界面显示「守护进程正在运行 · PID xxxxx · 巡检间隔 60 秒」；`selftest` 仍 **53 通过 / 0 失败**
- **同类问题自查**：事件日志里 `Exception Info: COMException (0x8001010E)` + 堆栈落在 `*.set_Text` / `set_IsEnabled` 就是这一类，都是「后台线程碰 XAML 控件」

### 界面视觉对齐 DeskBox 那类原生 WinUI 3 观感（23:56 重打包）
用户拿 DeskBox 1.5.9 的截图问「同样是 WinUI 3 怎么感觉不一样」。差的是三处，不是版本：

1. **标题栏**：原来用系统默认标题栏，顶部一条白/黑硬边，Mica 到那里就断了
   - 改 `ExtendsContentIntoTitleBar = true` + `SetTitleBar(AppTitleBar)`，自绘 48px 标题栏（应用图标 + 名称）；`AppWindow.TitleBar.PreferredHeightOption = Tall` 让系统按钮垂直居中；三个按钮背景 `Transparent`、前景按主题反色
2. **Mica 被盖死**：`SystemBackdrop = new MicaBackdrop()` 其实一直生效，但 NavigationView 自带的 `NavigationViewDefaultPaneBackground` / `NavigationViewContentBackground` 是不透明刷，把材质整个盖住 —— 等于白开
   - 覆写这几个 pane 背景资源为 `Transparent`，Mica 才从左侧导航透出来
3. **内容区没有层次**：改成 `NavigationView.Content` 里套一层 `Border`（实色底 + 左上 8px 圆角 + 1px `CardStrokeColorDefaultBrush` 描边），圆角缺口透出 Mica，像一块浮起的面板；正文不再跟着泛壁纸色

配套：
- `tools/shoot_winui.ps1` 加 `-Screen` 开关 —— Mica 由 DWM 在窗口后面合成，**`PrintWindow` 抓不到**，只能 `CopyFromScreen`；顺带把 `GetWindowRect` 换成 `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)`，否则截出来的图比真实窗口大一圈（含不可见调整边框）
- 导航图标从 `SymbolIcon` 换成 `FontIcon`（Fluent 图标码位），观感更接近 DeskBox
- **`ToggleSwitch` 统一成纯开关**（无「开/关」文字、贴右对齐）：两个坑叠在一起 ——
  ① `OnContent`/`OffContent` 的默认值是**本地化字符串**（中文「开/关」），把属性删掉不是不显示，而是回退到默认值，必须显式写 `OnContent="" OffContent=""`；
  ② 默认样式带 `MinWidth=154`（原本给文字留的位置），文字清空后这 154px 变成右侧空白、开关浮在中间，要配 `MinWidth="0"` 才会贴紧卡片右边缘、与下拉框对齐
- 深色主题实测：标题栏文字、三个系统按钮、导航文字均正常反色

仍与 DeskBox 不同的两处（有意保留）：
- 标题栏没放全局搜索框 —— 搜索在「标记清单」页内，`Ctrl+F` 已能直达
- 导航图标是单色（跟随主题），DeskBox 是彩色品牌图标

### 应用图标重做（2026-11-24 00:25 重打包）

**根因**：`FolderMarker3.csproj` 里从来没配 `<ApplicationIcon>`，编译出来的 exe 带的是 .NET SDK 的默认蓝色窗口图标。
任务栏、开始菜单、资源管理器、以及托盘（`TrayWin32` 走 `ExtractIconExW(SelfExePath(), 0, ...)` 从 exe 取）全都显示那一张。
`icons\app.ico` 那时候只被 `FolderMarker.iss` 的 `SetupIconFile` 用着，exe 本身没引用。

重做的图形：深色 squircle 底板（石墨蓝黑渐变 + 顶部柔光 + 内描边）上放一个浅色文件夹，
右下角歪 8° 贴一张蓝→紫→粉的渐变色卡，用白描边和投影跟文件夹分开。

设计取舍：
- **不透明底板而不是透明背景**：托盘只有 16px，透明底 + 白文件夹在浅色任务栏上会糊掉；深色底板在浅/深两种主题下都有稳定轮廓（`verify_shots/icon-tray-preview.png` 是实测对照图）
- **色卡放右下角、不居中**：居中长条读起来像按钮/进度条；挪到角上、加白缝、轻微倾斜才像"贴上去的标签"
- **三色而不是两色**：蓝 `#4084FF` → 紫 `#8B5CF6` 的色差太小，整块会发紫；加一段品红 `#EC4899` 才看得出"这里不止一种颜色"
- **16 / 20 / 24 走单独的绘制参数**（`small=True`）：底板几乎铺满、文件夹放大到 70%、贴纸加粗，否则 16px 下只剩一个白点
- **构图重心靠量不靠眼**：第一版只把文件夹左右对齐到 216..808，垂直是照「tab 顶 286 / 底 812」直接定的，结果整体偏下 36.5px。
  `tools/check_balance.py` 把「浅色低饱和 = 文件夹、高饱和 = 色卡」分离统计，输出 bbox 与质心相对画布的偏移；
  最终整体上移 44px（36.5 几何修正 + 8 光学补偿 —— 人眼觉得下方重，几何上略偏上才显得正），色卡中心 y 同步 674→630。
  修后 bbox 中心 `(512, 504.5)`：水平零偏移、垂直偏上 7.5，即光学居中。
  水平方向的不对称是设计本身（文件夹质心偏左 49.5 因为 tab 在左，色卡偏右 157 因为贴角），两者合计包围盒仍以 512 居中；
  要绝对对称就得放弃「贴角标签」这个概念

改到的地方：
- `FolderMarker3.csproj` 加 `<ApplicationIcon>icons\app.ico</ApplicationIcon>`
- `icons\app.ico` 重新生成为 10 帧（16~256，全部 PNG 压缩帧，和 `Ico.cs` 的写法一致）
- `packaging\Assets\logo.png`（MSIX 的 `Logo` / `Square150x150Logo` / `Square44x44Logo`）换成新图
- `tools/make_icon.py`：图标生成器，改色/改形状后 `python tools/make_icon.py` 一条命令重出全套 + 对照图
- `tools/extract_ico.ps1` / `tools/check_exe_icon.ps1`：从 ico 或 exe 里把帧导出来看（`System.Drawing.Icon` 读不了 PNG 压缩帧的 ico，得自己解析目录）

标题栏那个「强调色方块 + 文件夹字形」没换：它是 UI 元素、跟随用户强调色，跟品牌图标不是一回事。

### 安装器 / 卸载器改成 WinUI 3，解压阶段配一张 WinUI 风格启动卡（2026-11-24 05:55 重打包）

**原来长什么样**：Inno Setup 的向导窗口（VCL/Win32），标题栏、按钮、进度条全是系统老控件；
卸载器是 Inno 生成的 `unins000.exe`，**没有任何办法换皮** —— 这是这次改架构的直接原因。

**现在**：安装和卸载都是同一个 `FolderMarker3.exe` 的两个命令（`setup` / `uninstall`），
界面是 `ui/SetupWindow.xaml` 和 `ui/UninstallWindow.xaml`，和主程序同一套自绘标题栏 + Mica + 强调色按钮。

双击安装包会先出现一张 **460×180 的启动卡**：无边框、DWM 原生圆角 + 1px 描边 + 系统阴影，
**DWM 真 Mica 材质**上放 56px 应用图标、「文件夹标记 / 正在准备安装文件…」、
底部 3px 强调色进度条 + 右侧百分比。卡片**跟随系统深浅主题**（读 `AppsUseLightTheme`），
材质明暗 / 图标 / 文字 / 进度条 / DWM 描边整套翻色。
解压完停在 100% 写「正在打开安装界面…」。交接靠一个**标记文件**：安装窗口真正显示到屏幕上时
写 `--ready=<path>` 指定的文件，卡片轮询到它才退场 —— 不是「启动后等几秒」，更不是「等它关掉」。

**启动卡拿的是 DWM 真 Mica，不是仿的位图**。一开始判断「Inno 窗口拿不到 Mica」是错的：
外部诊断（`tools/probe_dwm_backdrop.ps1`）证明 `DWMWA_SYSTEMBACKDROP_TYPE(38)` 对 Inno 向导窗口
**能设能读**（设 2 读回 2，hr=0），manifest 也早就声明了 Win10/11。
真正挡住材质的只是 **Inno 一定会把客户区刷成不透明实色**，把 DWM 画在窗口底下的 Mica 盖死
（`Color := clNone` 也只是刷成纯黑）。

破法是把窗口变成 layered + 颜色键：

| 步骤 | API | 作用 |
|---|---|---|
| 1 | `DwmSetWindowAttribute(38, 2)` | `DWMSBT_MAINWINDOW` = Mica，DWM 在窗口底层画材质 |
| 2 | `DwmSetWindowAttribute(20, 0/1)` | `USE_IMMERSIVE_DARK_MODE` 按主题设；不设一律浅色 Mica |
| 3 | `GWL_EXSTYLE \| WS_EX_LAYERED` + `SetLayeredWindowAttributes(LWA_COLORKEY)` | 把 `WizardForm.Color` 那层底色抠成 `alpha=0`，Mica 透出来 |

三个必须踩对的点：

- **色键只能用中性色**：深色用纯黑 `#000000`、浅色用纯白 `#FFFFFF`。试过品红，
  ClearType 会把背景色混进字体的子像素抗锯齿，整行标题变成品红轮廓。
- **20 必须按主题设**：只设 38 时 DWM 画的是浅色 Mica，深色系统下会出现「深窗口 + 白卡片」。
- **图标要用色键版，而且必须 1:1 绘制**：`TBitmapImage` 不做 alpha 混合，
  普通图标是预合成底色的，Mica 随壁纸变色就会露出一块 56×56 方形。
  `tools/make_card_logo.py` 另出 `card-logo-key-*` 两套，背景就是纯黑/纯白，被一起抠掉。
  但第一版仍开了 `Stretch` —— 缩放插值在「图标色 ↔ 色键色」边界混出 `#020303`
  这类**不是精确纯黑**的过渡像素，`LWA_COLORKEY` 抠不掉，图标就有一圈黑描边。
  第二版改成 alpha 阈值**二值化**，黑边没了，但抗锯齿也被磨掉，圆角边缘发锐。
  最终版：**半透明边缘混合到 Mica 近似色**（浅 `#F1F4F6` / 深 `#1F2021`），
  只有完全透明区（a=0）才填色键色 —— 边缘有 3-4 级渐变，尾色又和周围真 Mica 几乎一致，
  黑边和锐边同时消失。按 DPI 预生成 56/70/84/112/168 五档、`Stretch := False` 一比一绘制。
  生成前查过 `app.ico`：没有纯黑像素，有 20 个纯白，浅色 key 版统一挪到 `#FFFFFE`。

**降级**：只有 Win11 22H2+（`CurrentBuildNumber >= 22621`）、`EnableTransparency=1`、
且 DWM 接受 38 时才走上面这条路；否则退回实色 + `tools/make_card_bg.py` 预烘的材质位图，
**绝不能把纯黑/纯白色键露给用户**。降级路径实测过（临时关透明效果跑一遍再恢复）。

> 判断有没有拿到真材质的硬证据：窗口自己刷的是纯黑/纯白，截出来却是 `#1A1F35` 这类
> 随壁纸变化的冷蓝/暖棕表面；同时真 WinUI 安装窗口采到 `#1A2031`，两者差 3 级以内。
> 失焦时按系统规则退回纯色，**不会变成透明洞**（`tools/probe_mica_inactive.ps1` 验证过）。

配色和字号不是随手挑的，是照着 `ui/SetupWindow.xaml` 缩一档取的：

| | 启动卡 | 安装窗口（WinUI） |
|---|---|---|
| 底色 | **DWM 真 Mica**（随壁纸实时变，实测浅 `#F1F3F9` / 深 `#1A1F35`） | 同一套 DWM 真 Mica（`#1A2031`） |
| 图标 | 56px，色键版：背景被抠成透明 | 56px |
| 标题 | 21px（16pt）Bold + 浅 `#1A1A1A` / 深 `#F5F5F5` | 26px SemiBold |
| 副标题 / 状态 | 13px（10pt）+ 浅 `#5D5D5D` / 深 `#C8C8C8` | 12.5px / 13px |
| 进度条 | 3px，轨道 浅 `#E6E6E6` / 深 `#4A4A4A`，强调 浅 `#005FB8` / 深 `#60CDFF` | 3px |

分层：

| 层 | 做什么 |
|---|---|
| `FolderMarker.iss`（Inno） | 压缩成一个 exe + 解压到 `%LOCALAPPDATA%\FolderMarker\_setup`（期间显示启动卡）+ 拉起 `FolderMarker3.exe setup --ready=<flag>`，然后立刻退出 |
| `Services/Installer.cs` | 真正的落地动作：复制文件、图标资源、老布局清理、注册表（自启 + 经典右键三级菜单）、快捷方式、证书 + sparse 包、卸载项、刷新图标缓存、拉起守护 |
| `ui/SetupWindow.xaml` / `ui/UninstallWindow.xaml` | 三页式界面：欢迎+选项 → 进度 → 完成；关闭时自己删掉 `_setup` |
| 卸载项 | `HKCU\...\Uninstall\FolderMarker` → `"{app}\FolderMarker3.exe" uninstall`（静默用 `--quiet`） |

旧的 Inno 安装逻辑（700 行 Pascal）留在 `tools/legacy-installer.iss.txt` 备查。

**踩到的坑（都写在代码注释里）**：

1. **Inno 的 `[Code]` 里没有 `TImage`**。脚本类只有 `TBitmapImage` / `TBitmapButton` 能显示图片，
   而 `TBitmapImage` 画 PNG 时**不做 alpha 混合**，透明区会变成白块 —— 所以图标（`tools/make_card_logo.py`）
   得先合到卡片底色 `#F3F3F5` 上再输出，96/144/192 三个尺寸按 DPI 挑。**卡片底色一改就得重新生成**，
   否则图标会留一个色差方块（把底色临时改成品红做对照时一眼就看见了）。
2. **`TPanel` 不关 `ParentBackground` 就完全不画 `Color`**，画的是主题背景。第一版进度条整个消失，
   就是因为它把 `#E6E6E6` / 强调色盖成了面板主题色。
3. **中文标签必须显式写「微软雅黑 UI」**。写成 `Segoe UI` 想靠 GDI 的 FontLink 自动回落是不行的：
   正文能落到雅黑，但**粗体会落到宋体上**，标题变成宋体加粗，一眼就不是 Windows 11。
   只有百分比这种纯数字留着 `Segoe UI`（字宽更窄，和 WinUI 的数字排版一致）。
4. **圆角和描边都交给 DWM，但千万别为了「让 DWM 认为这是正常窗口」去补 `WS_THICKFRAME`**。
   `DwmSetWindowAttribute(hwnd, 33, DWMWCP_ROUND=2, 4)` 不补边框样式也能生效；补了之后
   DWM 会在**客户区顶上留一条 6px 的边框/标题栏带**，颜色跟壁纸和强调色乱混，在浅色卡片上就是一条脏边
   （把底色临时改成品红做对照，它不跟着变色，才确认是 DWM 画的、VCL 面板盖不住）。
   描边用 `DWMWA_BORDER_COLOR(34) = #E0E0E0`，DWM 会顺着圆角画；自己摆四条 `TPanel` 的话四角会被裁出白点。
   `SetWindowRgn` 只留作 Win10 兜底 —— 它的 `bRedraw` 是 **BOOL（4 字节）**，
   声明成 Pascal 的 `Boolean`（1 字节）会参数错位、静默返回 0，窗口永远是直角。
5. **「取消」按钮会自己爬回来**。`CancelButton` / `NextButton` / `BackButton` **不在 `MainPanel` 里**，
   Inno 每次切页都会重新 `Visible := True`，`MainPanel` 本身也会被重新显示。
   只设 `Visible := False` 只能撑到下一次切页 —— 所以 `HideChrome` 既收 `MainPanel`，又把三个按钮
   **挪到 `Left := -3000`**（坐标不会被 Inno 改回来），并在 `InitializeWizard`、
   `CurPageChanged(wpInstalling)`、每次 `CurInstallProgressChanged` 里都调一遍。
6. **`[Code]` 段是 Pascal，注释是 `//` 不是 `;`**，从 `[Setup]` 段顺手抄过来会直接编译报错。
7. **`{tmp}` 在 Inno 里不是 `%TEMP%`**，被重定向到 `%TEMP%\is-XXXX.tmp\`，每次名字都不同。
   所以安装程序用 `AppContext.BaseDirectory` 定位 payload，不写死路径。
8. **解压那 4 秒的进度现在有地方显示了**。程序文件（164MB / 270 个）本身就是被解压的对象，
   窗口不可能先于它存在，但现在启动卡会实时读 `CurInstallProgressChanged` 画进度条和百分比。
   想再快只能牺牲体积（`Compression=zip` → 62MB / 3.2 秒；`none` → 163MB / 2.6 秒），当前仍是 `lzma2/normal`（48MB）。
9. **卸载器就运行在自己要删的目录里**。顺序是：能删的先删 → 被占用的改名 `.fm-old` → `cmd /c ping & rmdir` 延时清理。
   这里有个隐藏条件：**必须先把进程的当前目录挪到 temp**，否则「这个目录是某进程的 CWD」会让 `rmdir` 失败。
   第一版就栽在这 —— 文件删干净了，目录留了下来。
10. **新版右键菜单的 sparse 包以前故意不摘**（`Remove-AppxPackage` 在 DLL 被资源管理器占用时会无限等）。
    实测只要 1.3 秒，现在卸载会摘掉，但给了 20 秒上限，卡住就放它一马，不让卸载被挡住。
11. **`Progress<T>` 在 WinUI 3 里靠不住**：UI 线程没有 `SynchronizationContext`，`Report` 的续体会落到线程池，碰 XAML 直接 `RPC_E_WRONG_THREAD` 把进程带走 —— 和之前「点启动守护就崩」是同一个坑。
    进度一律走 `DispatcherQueue.TryEnqueue` 显式回 UI 线程。
12. **`deleteafterinstall` 会把安装窗口正在用的 DLL 删掉**。改成「拉起子进程后自己立刻退出」之后，
    Inno 在退出时清理 `[Files]`，而那时 WinUI 窗口还在跑：**没被加载的 DLL 被删掉，正在映射的 exe/dll 留下来**。
    于是点「安装」时 `System.Linq` 一加载就 `FileNotFoundException`，紧接着 XAML 在 `CoreMessagingXP.dll`
    里抛 `0xc000027b`，窗口直接消失、一个提示都没有（`Application.UnhandledException` 也抓不到，因为是原生 stowed exception）。
    修法：**解压目录挪出 `{tmp}`**（Inno 退出时会递归删自己的临时目录，拦不住），
    并且 `[Files]` 上**一个 `deleteafterinstall` 都不加**，收尾交给安装窗口自己。
13. **启动卡不能用「等进程退出」来交接**。第一版是 `Exec(..., ewWaitUntilTerminated)` 再 `Hide`，
    结果 `Hide` 永远走不到 —— 卡片一直挂在 100%，陪到用户点完「完成」才消失，看着就是卡死。
    也不能「先藏后启」，那样中间会露一段没有窗口的桌面。
    现在用标记文件：安装窗口第一次 `Activated` 时（`DispatcherQueue` 排空后）写 `--ready` 指定的文件，
    卡片每 80ms 轮询一次，读到再 `Hide`。冷启动约 4 秒，超时给 12 秒兜底。
14. **Mica 需要 manifest 里声明 `supportedOS`**。`app.manifest` 少了
    `<compatibility><application><supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/></compatibility>`
    这一段，系统会按 Win8.1 兼容模式对待进程，`MicaBackdrop` 设了也不显示，窗口就是一块死板的 `#F3F3F3`。
    补上之后背景能明确透出身后的壁纸/编辑器色调。**注意 Mica 在窗口失去焦点时会退回纯色，这是系统行为，不是 bug。**
15. **不要让 `cmd` 以 `_setup` 为工作目录去删 `_setup`**：删自己的 CWD 一定失败。
    另外 `ProcessStartInfo.ArgumentList` 会自动给带空格的参数套引号，`cmd /c` 收到一个整体带引号的命令串
    会当成程序名去找然后直接失败 —— 这类命令得用 `Arguments` 字符串拼。
    最终姿势：`del /f /s /q "<dir>\*"` 清文件 + `rd /s /q "<dir>"` 删空树，30 轮重试，工作目录设成 `%WINDIR%`。
16. **启动卡的材质不能用 `TPanel` 拼渐变**：Inno 的 `TPanel` 是窗口控件，会盖在 windowless 的
    `TLabel` 上面 —— 7 条横条铺满卡片之后，整卡文字和图标全消失，只剩进度条。
    `TBitmapImage` 是 windowless 的，第一个建、z-order 在底层，`Transparent` 标签才能画上去。
17. **`WizardForm.Color := clNone` 不是「透明」**：Inno 会把它刷成纯黑。
    但据此断定「Inno 窗口拿不到 Mica」是错的 —— `DwmGetWindowAttribute(38)` 能读回 2，
    DWM 一直在画，只是被这层不透明像素盖住了。用 `WS_EX_LAYERED + LWA_COLORKEY`
    把底色抠成 alpha=0 就透了（见本节上面的表）。
18. **卡片必须整套跟随 `AppsUseLightTheme`**：图标 / 文字 / 进度条 / 1px 描边全是写死的浅色值，
    深色下会变成「白方块 + 灰字 + 白边」。另外 `DWMWA_USE_IMMERSIVE_DARK_MODE(20)` 也要按主题设，
    否则 DWM 一律画浅色 Mica。
19. **色键只能用纯黑/纯白这类中性色**：彩色色键会被 ClearType 混进字体子像素抗锯齿，
    整行标题变成彩色轮廓（品红实测）。浅色色键还要查图标里有没有纯白像素，有就先挪到 `#FFFFFE`。
20. **layered 窗口不等于会变透明洞**：失焦时 Mica 按系统规则退回纯色，DWM 仍画表面，
    实测不会透出后面的窗口文字。
21. **进度事件必须节流**：Inno 每解一个文件就触发一次 `CurInstallProgressChanged`（几百上千次），
    每改一次 `BarFill.Width` / `LblPct.Caption` 都会让 layered 窗口重做颜色键 + Mica 合成，
    视觉上就是一卡一卡的。只在百分比真的变了才动控件，最多 101 次重绘。
22. **layered / colorkey 的设置要放到所有控件建完之后**：中途改 `WS_EX_LAYERED`
    会让 DWM 逐块重新合成材质。另外补 `DWMWA_TRANSITIONS_FORCEDISABLED(3)` 关掉窗口过渡动画。
    连拍（`tools/probe_card_startup.ps1` 从进程启动第一帧抓 110 帧）确认窗口是一次性完整出现，
    没有逐行刷新；`tools/probe_card_frames.ps1` 确认帧间差异只落在进度条那一行。
23. **右键菜单图标：两套菜单来源不同，必须分别改，且都不能带深色方块底**。
    - 经典菜单：`HKCU\Software\Classes\Directory\shell\FolderMarker` 的 `Icon` → `icons\menu.ico`；
    - 新版菜单：sparse 包 `packaging\Assets\logo.png`（清单 `VisualElements` 的 `Square44x44Logo`），
      Explorer 拿它画 flyout 父项图标。
    原来的 `menu.ico` / `logo.png` 都是 app 图标的深色圆角方块，16px 下 69% 不透明、主体近黑，
    在 Win11 新版菜单里就是「四周一圈黑底」。最终方案（`tools/make_menu_icon.py`）：从
    `icons/app-1024.png` 剥掉深色圆角底，**只留白色文件夹 + 右下角品牌渐变标签**，
    再沿轮廓加一圈中性灰细描边（`(108,112,120)`）—— 白文件夹在浅色菜单底本来会隐形，
    描边解决可见性，又不会变成整块黑框。生成 16/20/24/32/40/48 六帧 `menu.ico` 与
    256px 透明底 `logo.png`，两套菜单图形一致。
    - **换包必须递增版本**：`packaging\AppxManifest.xml` 的 `Version`（25 → 26）和
      `Services\Installer.cs` 的 `ShellExtVer`（16 → 17）都要 +1，否则安装器判定「已注册」跳过，
      Explorer 继续用缓存里的旧 logo。`RegisterMenu.ps1 -MsixPath <包> -AppDir <安装目录>` 重注册。
    - 换图标后要 `ie4uinit.exe -show` 或重启资源管理器刷缓存。
    - **新版菜单父项的黑底真正来源是 exe 内嵌图标，不是 logo.png**：清单 `Executable="FolderMarker3.exe"`，
      Explorer 取父项图标时读 exe 的 `ApplicationIcon`（`FolderMarker3.csproj` 的 `icons\app.ico`）。
      所以只换 `logo.png` 无效 —— 必须把 `icons/app.ico` 也换成去底白文件夹（10 帧 16..256），
      全量 `build_all.ps1` 重编让新图标嵌进 exe，再把新 exe 同步到安装目录，重注册 sparse 包。
      此时桌面/任务栏/安装包/经典菜单/新版菜单全部统一为去底白文件夹。
    - **纠正（重要）：`app.ico` 是 exe 主图标（桌面/任务栏/安装包），绝不能为了改菜单去动它**。
      用户要改的只是「右键菜单项」的图标，不是程序主图标。正确做法：`app.ico` 保持原版深蓝底方块；
      只改 `menu.ico`（经典菜单，注册表 Icon 指向）和 `packaging\Assets\logo.png`（新版 flyout 父项）。
      上一轮误把 `app.ico` 也换成去底白文件夹，导致桌面/任务栏图标被改——已从备份
      `verify_shots/menuicon/user-report/app-original.ico` 恢复（md5 3a96375da9），全量重编并同步安装目录。
    - **安装窗图标与菜单图标必须分开**：`SetupWindow.xaml.cs` 的 `LoadIcons()` 原本读 `Assets\logo.png`，
      而 `logo.png` 是给新版菜单的去底白文件夹——透明底在安装窗里会透出容器色，且显示成白文件夹。
      最终：新增 `packaging\Assets\app-hero.png`（原版深蓝圆角矩形底 + 白文件夹，256px，从
      `app-original.ico` 提取），`LoadIcons()` 优先读它，`iss` 把它打包到 `{app}\Assets`；
      `logo.png` 保持去底白文件夹只给菜单用。两者互不干扰。
    - **新版菜单四周的墨蓝色（teal, RGB 24/124/146）= Explorer 给 MSIX 图标镀的背景色（plated），可关掉**。
      火绒/WPS 是传统 win32 图标（注册表方式），直接透明贴菜单，所以没有这层色；我们是 MSIX 包方式，
      flyout 父项图标取包内 `Square44x44Logo`，缺 `resources.pri` 的 unplated 索引时 Explorer 就镀系统强调色。
      修复（`build_msix.ps1` 步骤 3b）：`packaging/Assets/logo.altform-unplated.png`（透明副本）+ makepri
      生成 `resources.pri`（`createconfig /dq zh-CN /pv 10.0.0` + `new /in FolderMarkerShell`），
      makepri 会把 `altform-unplated` 索引成 `AlternateForm-UNPLATED` candidate，
      Explorer 优先取它 → 透明生效、无 teal 底。包版本 26→27、`ShellExtVer` 17→18 触发重注册。
      参考：MS Learn「desktop-to-uwp-manual-conversion#optional-add-target-based-unplated-assets」。
    - **验证 unplated 是否生效**：`makepri dump /if <包>\resources.pri /of dump.xml`，正确结果是
      `NamedResource name="logo.png"` 下有 `Candidate qualifiers="AlternateForm-UNPLATED"` 指向
      `Assets\logo.altform-unplated.png`（不是把 unplated 图当独立资源索引）。若索引正确但 Explorer 仍镀色，
      是旧缓存 —— 递增包版本 + `ShellExtVer` 强制重注册，再 `ie4uinit -clear` + 重启 Explorer。
    - **改文件不影响已在运行的安装器进程**：Inno 启动卡图标在 setup.exe 启动时解压进内存，
      改 `card-logo-key-*.png` 只对下次运行的新进程生效。截图看到旧图标先确认是不是旧进程/旧缓存。

**验证**（真实双击安装包，非模拟）：

- 安装：311 个文件落到 `%LOCALAPPDATA%\Programs\FolderMarker`，菜单键 `1_colors`(9) + `2_clear` + `3_manage`、两个 Run 值、开始菜单快捷方式、sparse 包、卸载项全部就位
- 卸载：程序目录、`%LOCALAPPDATA%\FolderMarker`、注册表、快捷方式、sparse 包**全部清空**
- 启动卡：双击后约 0.4 秒出现（客户区 460×180），圆角 / 1px 描边 / 阴影 / 图标 / 进度条 / 百分比齐全，
  顶部无杂色条、四角无白点、**没有「取消」按钮**；安装窗口一出现（约 4 秒）卡片就退场，不留残影
  （`tools/probe_card.ps1` 按窗口矩形逐帧抓、`tools/verify_round.ps1` 把它搬到壁纸上验圆角与阴影）
- **卡片是真 Mica**：窗口自己刷纯黑/纯白，截出来却是随壁纸变的表面
  （同一台机器上先后采到 `#251D1F`、`#1A1F35`），真 WinUI 窗口同期 `#1A2031`，差 3 级以内
- 深色：白标题、浅灰副标题、亮蓝进度条、图标用色键版（四角 `#1A2033` vs 卡片 `#1A1F35`，
  方块消除）、1px 描边翻深；浅色：黑标题、图标完整无白洞
- 失焦：退回纯色但仍是完整表面，不会变成透明洞（`tools/probe_mica_inactive.ps1`）
- 图标边缘：二值化版曾把抗锯齿磨掉（发锐）；最终版边缘 3-4 级渐变、尾色贴近真 Mica，
  深色 `22201D → 1E1F20 → 1C1D1E → 272C37 → 29303D`，无黑描边也无方形色块
- 逐帧：`tools/probe_card_startup.ps1`（从启动第一帧抓 110 帧）+ `tools/probe_card_frames.ps1`
  （60 帧差异分析），窗口一次性完整出现，帧间差异只落在进度条行，大幅整窗变化仅 1 帧
- 降级：临时关掉 `EnableTransparency`，卡片正确落到预烘材质位图（`#251D1F`），
  不露黑白色键；跑完立刻恢复
- 浅色分支靠临时把 `AppsUseLightTheme` 设为 1 验证，跑完立刻恢复
  （`tools/probe_card_material.ps1` 抓卡片特写 + 整屏、`tools/probe_mica_color.ps1` 采真窗口色、
   `tools/probe_dwm_backdrop.ps1` 读 / 设 backdrop 属性）
  对比图在 `verify_shots/card-material-final/`
- 装完关窗：`%LOCALAPPDATA%\FolderMarker\_setup` 从 309 个文件变 0、目录消失
  （`tools/verify_setup_flow.ps1`：点安装 → 等完成页 → 正常关窗 → 逐秒盯清理）
- 装完 `selftest` 53 通过 / 0 失败

工具：`tools/probe_installer.ps1`（跑整个安装包，逐阶段截图 + 点完完成 + 检查清理）、
`tools/verify_setup_flow.ps1`（点安装 → 完成页 → 关窗 → 盯 `_setup` 清理）、
`tools/probe_setup.ps1`（单跑安装/卸载窗口）、`tools/probe_card.ps1`（启动卡逐帧）、
`tools/verify_round.ps1`（把启动卡挪到壁纸上验圆角阴影）、`tools/verify_mica.ps1`（把安装窗口搬到壁纸上验材质）、
`tools/probe_card_material.ps1`（抓启动卡材质特写 + 整屏环境）、`tools/probe_mica_color.ps1`（采真 WinUI 窗口的背景色）、
`tools/probe_dwm_backdrop.ps1`（读 / 设 DWM system backdrop 属性，定位 Mica 到底能不能用）、
`tools/probe_mica_inactive.ps1`（失焦后验证卡片仍是完整表面）、
`tools/probe_card_startup.ps1`（从进程启动第一帧连拍 110 帧）、`tools/probe_card_frames.ps1`（60 帧差异分析）、
`tools/probe_cardgone.ps1`（连拍确认卡片退场）、
`tools/make_card_logo.py`（生成普通版 + 色键版 × 5 档 DPI 共 20 张 1:1 图标）、
`tools/make_card_bg.py`（生成浅/深 × 1x/2x 四张降级材质底图）。
注意 Inno 会把自己复制到 `%TEMP%\is-*.tmp\` 再启动，所以要按**进程名**找窗口，不能只盯着最初那个 pid。
WinUI 3 的按钮跨进程 `InvokePattern.Invoke()` 会报 `0x80070002`（找不到 provider），点按钮只能用坐标 + `mouse_event`，
而且脚本得先 `SetProcessDpiAwarenessContext(-4)`，否则 UIA 坐标和光标坐标差一个 DPI 缩放。

## 2.x 功能对齐（2026-11-23 补齐）

3.0 迁移时丢过一批 2.x 功能，下面这些已经补回来了：

- **托盘常驻**：左键双击开管理台；右键菜单含「已标记的文件夹」子菜单、立即巡检、清理复制来的标记、
  暂停/恢复巡检、打开数据目录、退出守护、退出托盘；启动 30 秒后及每 4 小时检查更新（气泡点开关于页）
- **拖放标色**：把文件夹拖进管理台，用底部当前颜色批量标记（拖到共享盘输入框则只填路径）
- **取色器批量上色**：底部颜色下拉加「自定义…」，用同一个取色器给选中项统一上自定义色
- **详情条**：选中一行显示图标大图（64/128/256 可选）、完整路径、颜色/缓存/目录状态；双击行打开文件夹
- **清单自动刷新**：停在本页时每 3 秒检查 marked.txt 变化，别处标色立即出现
- **清理失效条目**：区分「真的没了」和「共享盘离线」，确认后再删清单 + 本机缓存 ico
- **清除全部标记**：设置页危险区，确认后逐个还原 desktop.ini
- **暂停巡检 / 自动清理副本**：守护页与设置页都能开关；守护页另有「全盘扫描并还原」「只清理某个目录…」
- **共享盘页**：输入框支持拖放；每个根显示标记数量与「可访问 / 当前连不上」；导入结果显示在页内
- **日志页**：关键字筛选 + 「只看异常」，可打开 refresh.log
- **窗口行为**：记住上次尺寸；Ctrl+F 聚焦搜索、F5 刷新当前页
- **缓存图标解析修正**：`<hash>-<color>.ico` 以前被当成未知 token 显示原始文件名，现在正确显示「蓝色 / 正常」

### 和 2.x 仍有差异的地方（功能等价，形态不同）

- 取色器：2.x 是 2D 色域面板 + 色相条，3.0 是 H/S/V 三根滑杆 + 十六进制输入，预设/最近色一致
- 主界面：2.x 的 WPF 抽屉展开动画，3.0 由 NavigationView 的 `EntranceNavigationTransitionInfo` 代替；标题栏已改为自绘 + Mica（见上一节），观感与 2.x 更接近而不是更远

## 已知待办（发布前必须完成）

- [x] 本机跑 `selftest`：**53 通过 / 0 失败**
- [x] 本机启动管理台，逐页截图检查 6 个页面渲染（`verify_shots\3.0-*.png`）
- [ ] ~~安装包已打出~~ ✅，但**尚未安装测试**：双击 `dist\FolderMarker-setup-v3.0.0.exe` 装一次，确认右键菜单可用、管理台能开、文件夹能标色
- [x] **决定与 2.x 的关系：覆盖替换**（2026-12-08 定案）。3.0 沿用 2.x 的 CLSID 和 DLL 名（`FolderMarker.Shell.dll`），装上即替换 2.x 的右键菜单，不支持两者共存。升级时保留用户数据目录（设置、标记清单、图标库、共享 INI）。
- [x] 关于页版本号：csproj 加 `<Version>3.0.0</Version>`，FileVersion 显示 3.0.0.0

## 发布策略

- 现在：**不发布**，不上传 GitHub Release，不更新 2.x
- 全部验证通过后：发 v3.0.0 Release，安装包名 `FolderMarker-setup-v3.0.0.exe`
- 发布后：后续小修复正常迭代版本号
