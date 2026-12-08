# FolderMarker 已知问题与修复记录

## 本轮修复状态（2026-11-30）

以下 14 项的修复代码已落地；下文原始描述保留作问题背景，不代表当前代码仍使用旧实现。

| 编号 | 当前处理 | 验证范围 |
| --- | --- | --- |
| BUG-01 | 写入返回真实结果；GUID 原子写入临时文件；失败不删活动缓存 | INI 回归测试 |
| BUG-02 | 路径规范化；锁超时直接拒绝操作，不进入写入/渲染 | 跨线程锁超时、路径别名测试 |
| BUG-03 | INI 读改写、set/clear 及清单提交覆盖整个加锁事务 | 并发图标/状态写入测试 |
| BUG-04 | 缩略图摘还与恢复共用路径锁；不删除第二份恢复文件；写入不再占用 `.fm_tmp` | 恢复互斥、双副本保留测试 |
| BUG-05 | 清理保留离线/失败项与缓存；清单读失败返回失败；卸载在还原失败/超时时停止；批量清除显示失败 | 隔离清理测试；卸载入口代码检查，未执行真实卸载 |
| BUG-06 | 不再按祖先 mtime 剪掉子树；只统计成功还原的项；遍历每 30 分钟执行一次 | 旧 mtime 祖先下的深层副本、还原失败测试 |
| BUG-07 | 去抖泵启动函数内部加锁且幂等；守护取得单实例锁后才启动 | 构建及调用路径检查 |
| BUG-08 | 壳缓存加载/重置加锁；返回调用方独立副本；移除预览缓存别名并释放副本 | 2 项图像测试，含 320 次并发加载/绘制/重置 |
| BUG-09 | 下载总等待上限 10 分钟，超时取消；处理取消与晚到回调；版本检查请求有超时 | 构建及代码检查，未执行在线更新 |
| BUG-10 | 程序/图标复制失败回滚后报错；回滚失败保留备份路径；注册表键和多余 HICON 释放 | 复制成功、失败回滚、取消回滚测试；句柄代码检查 |
| BUG-11 | 批量命令转到后台线程；统一防重入、禁用操作控件；报告失败数量 | WinUI 构建，待实际界面验收 |
| BUG-12 | 重建前保存选中路径并恢复；恢复期间抑制详情收起；批量操作期间暂停轮询刷新 | WinUI 构建，待实际界面验收 |
| BUG-13 | 原生缩略图缓存严格匹配内容签名；签名变化、损坏或缺失时重新抓取，失败时保留已提交图标供下次重试 | RenderSafety 8 项缓存与并发渲染测试 |
| BUG-14 | 管理日志页和打开文件按钮读取引擎实际日志目录；当前日志文件不存在时回退旧数据目录 | LogSafety 8 项路径、尾部读取与锁定测试 |

验证命令见 `tools/tests/README.md`。尚未执行真实 SMB 断线/权限变化、图形界面交互、安装卸载和在线更新的端到端验证。
自动副本扫描仍受原有的最大深度 8、总目录数量 200000 和系统/依赖目录跳过规则限制；超过范围请手动指定目录清理。
安装回滚覆盖程序和图标复制阶段，不宣称注册表、快捷方式及扩展注册也是全事务回滚。

---

## 原始排查记录（修复前）

排查时间：2026-11-27。以下问题都已在代码里核实过，但本次未修（改动面大 / 需要单独设计）。
已修的 11 条不在本清单里。编号可直接用来指认要修哪一条。

---

## A. 数据损坏风险（优先级最高）

### BUG-01 · desktop.ini 写失败被当成功，会删掉还在引用的缓存 ico
- 位置：`src/core/IniIo.cs` → `WriteIni`（无返回值）；调用方 `src/core/Cache.cs` → `DowngradeToPlain`、`SetIconValue`
- 现象：`WriteIni` 重试 8 次后**静默返回**，调用方拿到"成功"立刻 `DeleteCacheIcons` 把 `<hash>-*.ico` 删了。
  实际 ini 没写成（共享盘只读 / 被占用 / 磁盘满）时，desktop.ini 仍指向旧 ico，文件夹掉成空白图标。
- 触发：共享盘抖动、目标文件夹只读、磁盘满。
- 建议：`WriteIni` 返回 bool；调用方失败时**不删缓存、不移除清单**，并写 error.log。

### BUG-02 · PathLock 超时后不持锁照样写文件
- 位置：`src/core/IniIo.cs:34` → `PathLock`（`mtx.WaitOne(3000)` 返回值被忽略）
- 现象：另一个进程持锁超过 3 秒时，两个进程并发 read-modify-write 同一个 desktop.ini / 标记清单，
  互相覆盖（丢 `[FolderMarkerState]`、丢 `IconResource`、吞清单记录）。
- 触发：共享盘慢写、右键 set/clear 与守护进程巡检撞车。
- 建议：`WaitOne` 超时返回 false 时放弃本次写入并报忙；至少不要在未持锁时写。

### BUG-03 · 部分 ini 写路径根本不进锁
- 位置：`src/core/Ini.cs:244` → `EnsureStatePath`；`src/core/Cache.cs` → `SetIconValue`；`src/core/IniIo.cs:155` → `TakeIniHealed`
- 现象：`PathLock` 只包了 `RunFolderCommand`/`ClearOne`/`AddMarked`/`RemoveMarked`，上述三处裸写 desktop.ini。
  与 BUG-02 叠加，并发改同一文件时内容丢失。
- 建议：所有 desktop.ini 写路径统一经 `PathLock`。

### BUG-04 · `.fm_tmp` 恢复与抓图线程互相踩
- 位置：`src/core/Watch.cs:128` → `RecoverParkedIni`；`src/core/Icon.cs` → `GrabNativeSandwich`
- 现象：抓缩略图时把 desktop.ini 挪成 `.fm_tmp`（窗口长达 3×150ms 重试），巡检线程此刻看到"parked 在、ini 不在"
  就把 ini 移回去，抓图线程抓到的是**已标记的图标**，finally 的还原还会失败。
- 触发：右键换色的同时守护进程正在巡检该文件夹。
- 建议：`.fm_tmp` 的摘/还/恢复统一走 `PathLock`；`RecoverParkedIni` 只回收超过 30 秒的残留。

### BUG-05 · 卸载 / 清空全部：离线条目跳过但仍删清单和缓存
- 位置：`src/core/Mark.cs` → `RunCleanup`（`File.Delete(MarkedListPath())` 等）；`Services/Engine.cs` → `ClearAllMarks`
- 现象：共享盘离线/只读导致还原失败的文件夹被 `continue` 跳过，但清单随后被整体删除、缓存目录被清，
  这些文件夹的 desktop.ini 仍指向 `%LOCALAPPDATA%\FolderMarker\cache\*.ico` → 图标变空白且**无法恢复**。
- 触发：卸载时有共享盘不在；或「清空全部标记」时部分路径不可写。
- 建议：只删除真正还原成功的记录；跳过/失败的条目保留清单或写遗留日志，并在界面上提示。

## B. 功能漏检

### BUG-06 · 自动清理副本的 mtime 剪枝会漏掉深层复制的副本
- 位置：`src/core/Watch.cs:618` → `RunAutoDemark` / 剪枝判断（`mtime < _lastAutoDemark.AddSeconds(-2)` 就整棵子树跳过）
- 现象：把副本复制进 `C:\a\b\c` 只更新 `c` 的 mtime，`a`/`b` 不变 → 下轮增量扫描在 `a` 处被剪枝，
  `c` 里的副本**永远**扫不到。
- 建议：剪枝只对"自上次扫描后未变化且已完整扫过"的子树生效（记扫描水位），或每 N 天全量兜底一次。

### BUG-07 · 巡检会启动两个去抖泵线程
- 位置：`src/core/Watch.cs` → `StartWatchPump` / `RebuildWatchers`（`_pumpStarted` 只在 RebuildWatchers 里置位）
- 现象：`RunWatch` 先无条件 `StartWatchPump()`，首次 `RebuildWatchers` 又起一个 —— 双泵各自轮询 `_pendingFolders`，
  浪费 CPU，还放大 BUG-03/04 的并发窗口。
- 建议：`StartWatchPump` 内部用 `_pumpStarted` 自锁，只起一次。

### BUG-08 · 壳图标缓存静态字段无锁
- 位置：`src/core/ShellIndex.cs` → `LoadShell`/`LoadClosedShell`/`_previewShell`；`src/core/Icon.cs` → `ResetShell`
- 现象：泵线程与巡检线程并发首次加载时双方都构建，一方的 Bitmap 被覆盖 → GDI+ 句柄泄漏；
  `ResetShell` 在另一线程正用时 Dispose → ObjectDisposedException。
- 建议：加载加 `lock` 或 `Lazy<Bitmap>`。

## C. 健壮性 / 边界

### BUG-09 · 更新下载无超时
- 位置：`src/core/Update.cs` → `done.WaitOne()`（无参数）
- 现象：网络栈卡住时更新线程永久挂起，托盘的更新检查也跟着卡。
- 建议：`WaitOne(10 分钟)` 超时后 `CancelAsync()` 并报错。

### BUG-10 · 安装复制失败静默报"安装完成"（另含两处句柄泄漏）
- 位置：`Services/Installer.cs:81` → 复制循环 `catch { }`；`:52` → `OpenSubKey` 不 Dispose；
  `src/core/TrayWin32.cs:312` → `ExtractIconExW` 双句柄只用一个
- 现象：目标被占用/磁盘满时缺文件但显示成功，之后运行才崩；注册表键与 HICON 泄漏。
- 建议：统计失败数，非 0 报错并回滚；`using` 包注册表键；未用的 HICON 补 `DestroyIcon`。

## D. 体验 / 响应

### BUG-11 · 多选操作在 UI 线程同步跑引擎，界面假死
- 位置：`ui/Pages/MarksPage.xaml.cs` → `Apply_Click` / `Undo_Click` / `RebuildAll_Click`
- 现象：`Engine.RunEngine(..., waitForExit:true)` 对选中项逐个同步执行（每个最长 120s），
  选中 N 个就阻塞 N 次；期间按钮还能点，松开后排队的点击会再执行一遍。
- 建议：改 `await Task.Run(...)`，执行期间禁用相关按钮（和「清理失效条目」的做法对齐）。

### BUG-12 · 3 秒轮询重建列表会丢掉选中态和详情
- 位置：`ui/Pages/MarksPage.xaml.cs` → `_timer.Tick` → `LoadMarks()`（全量重建 `_all`/`_groups`）
- 现象：托盘/守护进程一改 marked.txt，正在多选或看详情的用户：选中全丢、详情抽屉自动收起。
- 建议：重建前后按 `Path` 恢复选中集；或改成增量 diff 更新。

---

**优先顺序建议**：BUG-01/02/03/05（数据损坏）→ BUG-11/12（日常交互）→ BUG-04/06（竞态与漏检）→ 其余。
