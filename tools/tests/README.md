# 隔离回归测试

### 文件夹刷新与缓存恢复

```powershell
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\RefreshSafety -c Release --no-launch-profile
```

`RefreshSafety` 使用实际巡检、ICO 渲染和 Windows Shell 调用。两个临时用户目录访问同一个临时文件夹，测试共享盘引用、写入失败后重试、重建退出码、修改时间、图标损坏、只读标记和关闭自动跟随。共享盘路径判定由测试替代，未接入真实 SMB 服务。

### 更新、安装与回滚

```powershell
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\WorkflowSafety -c Release --no-launch-profile
```

`WorkflowSafety` 直接编译版本判断、托盘更新缓存、顶部新版提示状态、更新流程、安装策略和文件复制事务。验证启动检查只展示新版提示、不擅自安装；忽略或关闭提示、网络失败时保留重试状态、手动更新按钮执行安装、旧版本会清除过期提示。并用临时目录模拟升级后离线打开菜单、三/四段版本比较、无效标签和过期日志，覆盖并发请求、下载及安装器启动失败；以临时文件验证升级失败时先还原文件再恢复旧菜单，并验证自启迁移。不会联网、调用安装器、注册菜单或修改启动项。

### 独立卸载入口

```powershell
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\tests\UninstallEntrySafety\run.ps1
```

20 项检查编译实际原生入口、UninstallEntry 和 AppIdentity 逻辑，用测试替身充当同目录主程序。覆盖稳定程序名、新旧守护进程名称识别、按名单清理旧组件、GUI 子系统、产品信息、中文/空格路径、工作目录独立、确认与静默参数、等待和失败退出码、缺失/损坏组件、隔离注册表中的卸载命令，以及旧 Inno 清理不误删 Uninstall.exe。测试只在独立临时目录和唯一注册表测试键中操作，不运行真实卸载或修改开始菜单。

在项目根目录运行：

菜单注册的隔离检查入口是下面的 RegisterMenuSafety.ps1：从正式注册脚本提取并执行实际流程，在独立 PowerShell runspace 中拦截包查询、注册、卸载及日志写入。覆盖同目录跳过、大小写和尾斜杠、目录迁移、版本变化、包状态异常、路径读取失败、签名回退及无效安装包；不会实际注册或卸载扩展。可加 -CheckInstalledBinding，只读调用 Windows 包接口，核对本机已安装扩展的真实外部目录及跳过判断。临时目录仅在 build 下创建并在结束时清理。

NotificationStackSafety 的纯模型项目显式列出四个编译文件；WinUIProbe、MarksSelectionProbe、WindowTitleBarProbe、TrayMenuProbe 仅由 WinUIProbe.targets 加入独立界面探针，新增界面测试不会混入模型项目。

### 单进程常驻与托盘菜单

```powershell
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\ResidentSafety -c Release --no-launch-profile
```

`ResidentSafety` 直接编译 `WatchService` 和常驻入口的页面映射。用可控的工作负载测试后台 STA、取消、间隔唤醒、快速重启和提前结束，不创建真实托盘、不读写用户数据。`NotificationStackSafety/TrayMenuProbe.cs` 在真实 WinUI 探针里验证首次和复用时的鼠标紧凑状态、40 DIP 最小行高、分隔线、亚克力背景、重复右键、点击只回调一次、取消、菜单复用、同长度清单变更和托盘关闭释放。

常驻托盘不再启动 `traymenu` 或交换文件。下列测试仅验证旧命令兼容性，不代表常驻进程的端到端验证。

~~~powershell
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\TrayMenuSafety\TrayMenuSafety.csproj --configuration Release --no-launch-profile
# 先运行 tools/build.ps1。仅启动菜单子进程，选择“打开管理”只返回编号，不实际打开管理窗口。
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\tests\TrayMenuClick.ps1 -ExePath .\bin\x64\Release\net8.0-windows10.0.19041.0\win-x64\FolderMarker.exe -Mode Invoke -MissingResultDirectory
~~~

TrayMenuClick 在 build 下建立独立空目录，MissingResultDirectory 会在选择前仅删除该空目录，复现目录消失；新代码应重建目录并返回 1。Pointer 模式会移动鼠标并点击菜单，检查命中属于测试进程才发送输入；窗口被其他应用遮挡时停止，不点击其他应用。默认 Invoke 使用自动化接口，不发送全局鼠标输入。它不会向已安装托盘发送操作，也不验证主托盘的命令执行或安装后的完整流程。

```powershell
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\IniSafety\IniSafety.csproj --configuration Release -p:NuGetAudit=false --no-launch-profile
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\RenderSafety\RenderSafety.csproj --configuration Release -p:NuGetAudit=false --no-launch-profile
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\FolderIconStyleSafety --configuration Release --no-launch-profile
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\LogSafety\LogSafety.csproj --configuration Release -p:NuGetAudit=false --no-launch-profile
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\IconStyleSafety\IconStyleSafety.csproj --configuration Release --no-launch-profile
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\tests\RegisterMenuSafety.ps1
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build.ps1
```

`IniSafety` 编译实际 INI、标记、清理、命令、副本遍历和安装复制代码，直接读写隔离清单，替换 Shell、渲染与数据目录。覆盖同名 ICO、第三方图标、旧式索引、多次换色、首次撤销及清单并发。验证被占用/损坏文件、锁超时、恢复文件冲突、并发事务、离线清理、深层副本及复制回滚。 本次还覆盖原生预览签名不随样式刷新时间戳变化、文件内容改变时按需重抓，以及并发调用只抓取/发布一次。

`RenderSafety` 编译实际壳缓存、原生预览缓存与 ICO 编码代码，使用确定性的测试位图替换系统图标来源，验证副本所有权、多线程加载/绘制/重置、签名失效重抓、损坏缓存、抓图失败后重试，以及旧图被内存映射时更新多分辨率 ICO。签名计算、Shell 抓图和图像可信度检查使用测试替身，不代表真实 Explorer 预览已验收。

`FolderIconStyleSafety` 的 11 项检查验证三款样式的编号、轮廓、Win10 分层素材和缩略图透视，以及 macOS 在 16–256px 下的空/非空纸边、前盖和阴影。`IniSafety` 还覆盖固定路径下的资源号轮换、旧索引迁移、被映射的纯色图标、共享文件名、快速切换取消、第三方修改保护和写入失败回滚。

实机验收：保持同一窗口打开，在小图标、列表、详细信息、大图标和超大图标下连续切换 Win11 → Win10 → Win11 → macOS → Win11，检查纯色、带图片、自定义色、文档及子目录标记，不按 F5 或重新进入目录。小图标回归还要在隔离目录里模拟替换 Win10 ICO 后、提交 INI 前中断，让列表先按旧 Win11 引用读取竖版图标，再切回 Win11，应恢复横版。macOS 添加第一个普通文件时只露窄纸边，编辑或增加文件不重画；删除最后一个文件或子目录后恢复空文件夹。

`LogSafety` 编译实际日志路径解析和尾部读取代码，验证程序目录日志、旧数据目录回退、并发读写、UTF-8 尾部读取和锁定错误处理。

`IconStyleSafety` 编译实际样式策略和经典菜单图标映射，13 项隔离测试覆盖列表顺序（彩色/白色/黑色/跟随系统）、旧编号兼容、非法值回退、系统模式明暗映射、七个颜色圆点不变及缺失资源逐项回退。调色盘在彩色和跟随系统模式下深色用 H、浅色用 L；显式白色/黑色仍用对应单色版。自定义图标使用专用 A 及其单色资源。仅调用纯映射函数，不写系统主题、真实设置或注册表。原生扩展同样使用受测的 `src/shell/icon_style.h`：

```powershell
& .\tools\zig\zig.exe cc -O2 -o build\icon_style_native_test.exe tools\tests\icon_style_native.c
& .\build\icon_style_native_test.exe
```

`NotificationStackSafety` 测试通知堆叠的纯模型和实际 `AppNotifications` 服务：最多五条、独立 2500ms 生命周期、最旧淘汰、过期回调幂等、宿主卸载后可复用，以及每层向上 14px、缩小 5%、卡片表面保持不透明。服务用受控调度器验证后台线程投递、空消息忽略、无宿主不缓存、关闭/替换宿主后丢弃旧请求、并发调用及显示/日志异常隔离：

```powershell
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\NotificationStackSafety\NotificationStackSafety.csproj --configuration Release --no-launch-profile
```

真实 WinUI 探针使用独立构建/输出，复用实际 App 资源和页面，并按 MainWindow 的 `Frame + 同级通知覆盖层` 布局加载宿主，覆盖空堆栈、六条淘汰、绘制顺序、深浅色、窄窗口换行、卸载清理和独立过期；并检查首帧前不提交最终透明度、目标不变时保留动画、连续触发时动画交接保持当前值，以及入场期间调整宽度后重新对齐。Sonner 风格版本还检查固定 44px 底部锚点、统一宽度和前卡高度、后排内容隐藏且表面实色，以及退场期间的连续新增/淘汰与过期回调隔离。全局服务检查包括：实际外观/常规/设置页的反馈调用、切页保持原卡片与动画、后台线程通过真实 DispatcherQueue 投递、卸载/重载不补发旧通知、窗口关闭时立即解除绑定：

```powershell
# 先生成正式 XAML 和 resources.pri，再构建独立探针；不会替换当前安装版。
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build.ps1
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\tests\NotificationStackSafety\run-ui-probe.ps1
```

探针加载实际页面，会读取已有设置，但只直接调用反馈函数，不操作设置控件、不写设置、不启动主窗口/托盘/守护进程、不替换安装目录；运行前后校验设置文件哈希。它不覆盖 MainWindow 的完整启动/关闭和系统集成。采样在渲染回调中读取动画属性，记录到 `verify_shots/stack-*/frames.csv` 和 `rapid-frames.csv`；采样期间不做 PNG 编码/磁盘写入。它验证 UI 动画状态连续性，不等价于桌面合成器的逐帧像素录像，不能单凭测试通过认定所有环境的肉眼闪烁都已消除。深浅色、窄布局和跨页调用截图也存放在相同输出目录。

### 统一窗口标题栏

安装完成页的独立界面检查使用真实 SetupWindow，直接调用成功/失败界面回调，不执行安装、不复制文件或注册菜单。四个独立进程分别验证：成功页默认勾选“启动文件夹标记”，仅点击“完成”时启动一次；取消勾选后只退出；安装失败隐藏启动选项且关闭时不启动；启动失败保留安装成功状态、显示错误并允许退出。还检查成功页保持打开、没有独立“立即启动”按钮，进度动画与后续进度更新已停止。启动边界注入计数函数，不打开已安装程序；探针输出目录不属于安装暂存目录，因此不会启动暂存清理：

~~~powershell
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\tests\NotificationStackSafety\run-ui-probe.ps1 -Label setup-finish-page -SetupCompletion
~~~

同一个真实 WinUI 探针还创建取色窗口（虚构目标目录、仅返回模式，不应用颜色），验证它与自定义图标窗口的实际标题栏均高 48px、图标均为 24px 的应用图标、标题为 13px SemiBold，原生窗口按钮采用 Tall 高度。浅色、深色分别验证标题和窗口按钮配色并截图；同时验证 HEX/RGB 输入及滚动后底部操作仍可到达。管理、安装、卸载窗口共用相同样式和 `WindowTitleBar`，构建检查其 XAML；探针不启动这些窗口的安装、卸载或管理台流程。通知入场采样按 600ms 实际时长覆盖动画，避免高刷新率下固定 32 帧提前结束。

### 标记清单选择

界面探针还覆盖标记清单的独立行预览与复选框批量选择：原生单行高亮只驱动下方预览，复选框通过实际控件的自动化 Toggle 动作切换，通过设置原生 SelectedItem 触发真实 SelectionChanged 路径；验证勾选 A/B、预览 C 时批量目标仍只有 A/B，全选/清除不切换或重播预览，新模型刷新按路径分别恢复两套状态，筛选及折叠展开不残留隐藏目标或预览。双击目标解析验证点击行优先于已勾选行，且排除复选框。深浅色截图显示不同的预览行与勾选行。使用虚构目录行，不启动 Explorer、不发送全局鼠标输入、不修改文件夹。这里验证的是控件状态与目标解析，不代替安装后鼠标/触控的完整端到端验收，自动化 Toggle 也不覆盖物理指针事件的冒泡路径。

### 全局通知调用

管理窗口进程中的页面/业务代码可按需调用，不需要持有窗口或控件引用：

```csharp
using FolderMarker.WinUI3.Services;

AppNotifications.Show("操作已完成");
// 后台任务同样调用 Show，服务通过宿主捕获的 DispatcherQueue 回到 UI 线程。
```

入口位于 `Services/AppNotifications.cs`；样式为 `App.xaml` 的 `AppNotificationStyle`；唯一 `IsGlobalHost=True` 的 `NotificationStack` 位于 `MainWindow.xaml` 的内容 Frame 同级，不属于任何页面。宿主加载时注册服务，卸载/窗口关闭时注销并清空动画；不在新窗口补发旧请求。现有外观、常规、设置页的 `Flash` 共用此入口，原有确认框、错误对话框和其他未调用的操作保持原样。空白消息、无宿主、调度器拒绝或退出中的调用会安全忽略；显示异常记录到 `ui_error.log`，不传播给业务调用方。该入口只作用于当前管理窗口进程，不是系统通知，也不启动窗口、不接收托盘/守护/取色器独立进程的跨进程请求。

布局/生命周期状态关系参考 [Sonner 源码](https://github.com/emilkowalski/sonner/tree/8e4662b39255120b62138312058f5d77c0139a5e/src)，实现使用原生 WinUI Canvas、InfoBar 和 Storyboard，不引入网页、React 或额外运行时。入场/重排约 400ms，退场约 200ms；退出检查为 UI 调度和动画结束预留余量，不要求在截止时间后的某一毫秒刚好移除。Windows 关闭动画时直接应用最终状态。本次不增加悬停展开、拖拽或点击操作。

原生策略覆盖 28 项断言。UI/托盘接入仍需人工验证：选择最后一项后切换 Windows 深浅模式，调色盘深色 H、浅色 L，其余非颜色图标深底白、浅底黑；彩色模式的调色盘同样随主题切换。Windows 自定义模式下托盘跟 `SystemUsesLightTheme`、菜单跟 `AppsUseLightTheme`，不跟主窗口的手动主题。手动白色/黑色不受主题覆盖，重开软件后选择应保留。现代菜单每次读取当前主题；经典菜单由运行中的托盘或管理窗口刷新（两者都退出时不常驻监听）。

默认测试仅在各自新建的临时目录中操作，不使用已安装配置，不改真实文件夹图标，不注册菜单，不运行安装/卸载/在线更新。结束后清理本次测试创建的临时文件。下面的 --native-shell 为显式启用的例外：会调用真实 Shell 接口，但目标仅限当次测试新建的目录。

测试不覆盖真实共享盘行为、完整 WinUI 交互或安装器系统集成，构建通过也不等于这些场景已验收。

## 自定义图标嵌入同步

IniSafety 默认还编译正式 EmbeddedIcon，实现 Z85 分块、可选 Brotli、长度/哈希/当前引用校验和逐帧验证。79 项默认检查中包含 18 项同步检查，覆盖独立空数据目录模拟第二台电脑、只读 INI、不改写接收文件、缺失/损坏本机副本、旧标记补写与失败退避、换图/换色/清除、Shell 改写载荷后的补回、未知版本和损坏/截断输入、2 MiB ICO 及 8 MiB INI 上限。

~~~powershell
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\IniSafety\IniSafety.csproj --configuration Release --no-launch-profile
# 显式启用真实 Windows Shell 调用；只操作本轮新建的测试目录。
& .\tools\dotnet\dotnet.exe run --project .\tools\tests\IniSafety\IniSafety.csproj --configuration Release --no-launch-profile -- --native-shell
~~~

四项图标原生检查中，一项验证上色和切换样式时 Shell 资源号与最终 INI 一致，另三项分别使用 64 KiB、512 KiB、2 MiB 的有效传统 ICO（附加随机尾部数据以覆盖大文件且保留原始字节），通过实际 SHGetSetFolderCustomSettings 设置/清除，经 Windows INI 接口查询最终图标引用，再模拟空本机缓存还原完整图像。另有五项文件夹备注原生检查：通过 SHGetSetFolderCustomSettings 写入 InfoTip，核对 InfoTip 与 System.Comment 同值，验证清空后文件夹属性恢复、图标标记前后备注仍可读取，并覆盖旧版显示选项迁移及“备注列”本机偏好按父级资源管理器视图区分。自动测试不修改真实 Explorer 列布局；IColumnManager 增删列另用独立临时目录手动验证，并确认保留已有列以及关闭/重开后的状态。普通文件夹的备注列与 InfoTip 仍共用同一个备注值；测试不会访问已安装设置、修改注册表或测试真实 SMB。

## 右键菜单图标

选定自定义 A、深色调色盘 H、浅色调色盘 L 的资源生成与验证（需要 Node 和 `@resvg/resvg-js` 2.6.2，安装到 `build/menu-design-tools`）：

```powershell
node tools/build_selected_menu_icons.cjs
node tools/tests/selected_menu_icons.cjs
```

验证 63 个实际 ICO 帧（16/20/24/32/40/48/64/128/256）、SVG 一致性、各样式透明轮廓一致、L 默认回退；预览目录存在时还逐尺寸比对用户选定的 A/H/L。最终对照图为 `verify_shots/menu-selected-HL/selected.png`。这些验证不等于实际 Explorer 的端到端验收。

橡皮擦继续保留 E「燕麦松蓝」。其旧生成与测试需要 Python 3 和 Pillow，生成器只改写橡皮擦三套资源；调色盘和齿轮只读取用于对照图：

```powershell
python tools/make_menu_icons.py
python -m unittest discover -s tools/tests -p test_menu_icons.py -v
```

Python 测试读取调色盘、橡皮擦和齿轮实际 ICO 数据，覆盖有效尺寸、透明轮廓、小尺寸层次、黑白区分、留白和源图。旧对照图为 `verify_shots/menu-icons-E-3styles.png`，其中调色盘为默认 L。

正式矢量源和预渲染 PNG 位于 `icons/src/fluent-menu/`。橡皮擦修改 SVG 后先执行 `python tools/prepare_menu_sources.py` 生成黑白 SVG，再运行 `node tools/render_menu_sources.cjs [resvg模块路径]`，最后运行 Python ICO 生成器。调色盘和自定义图标统一使用上面的 Node 生成器，避免旧流程覆盖 H/L。

ICO 随正式构建输出；本次还修改了主题选择逻辑，部署时需要配套更新 EXE、原生 Shell DLL 和 sparse 包。测试不修改安装目录。
