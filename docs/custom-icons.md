# 自定义文件夹图标

入口：选中文件夹 → 文件夹标记 → 自定义图标。新版菜单和经典菜单共享同一处理流程。

窗口打开时不会自动弹出文件选择器。在窗口内点击“选择文件”后选择图片，校验通过即应用；取消选择会保留窗口及上次的预览、结果，不修改目标。处理期间禁用重复选择和关闭，完成后隐藏进度条，并通过状态卡片显示成功、部分失败或失败。未完成的文件夹路径可展开查看。

- 支持 ICO、PNG、JPG/JPEG。文件最大 2 MiB，图片宽、高均不超过 1024 像素。
- PNG/JPEG 等比例缩放、透明补边，不拉伸、不裁切、不自动抠图。JPG 原有背景保留。
- 生成 16、20、24、32、40、48、64、128、256 像素的 ICO 图层；有效标准 ICO 的原始多分辨率数据保留，不重新压缩。
- 替换整个文件夹图标，不叠加彩色外壳或文件夹内容缩略图。
- 多选只选择一次图片，最多 4096 个文件夹；逐项处理，最终显示成功/失败数，失败项可重试。
- 取消或图片校验失败不会修改目标。写入失败会尝试恢复原 INI；恢复不完整会保留追踪并记录日志。
- “清除标记”恢复第一次标记前的图标；“恢复上次颜色”只记录颜色，不会把图片标识当颜色使用。
- 自动规则和巡检不会把自定义图片变成颜色标记；用户明确重新选色仍可替换。

## 存储与边界

独立图标副本位于 `%LOCALAPPDATA%\FolderMarker\imported-icons`，按图标内容 SHA-256 去重；实际显示副本仍在 `cache`。删除原图不影响使用，缓存缺失或损坏可从独立副本恢复。升级保留独立副本，“清除标记”暂不回收共享副本；完成卸载还原后才按既有卸载流程清理。

当前版本已接入 [自定义图标嵌入同步](embedded-icon-sync.md)：完整 ICO 按需无损压缩并编码进已有 desktop.ini，另一台安装兼容版本并配置共享根的电脑可恢复到自己的本地图标库和缓存，不额外向共享目录放 ICO 文件。设置新标记或补写旧载荷仍需要共享目录写权限；读取完整载荷恢复本机副本只需共享目录读权限。真实两机 SMB/NAS 行为仍待验收。旧版本不具备这套载荷接收能力。

## 构建和验证

在仓库根目录依次执行（不要并行启动旧 Zig 编译器和大型构建）：

```powershell
& tools/dotnet/dotnet.exe run --project tools/tests/IniSafety/IniSafety.csproj -c Release
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/build.ps1
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/build-shell.ps1
& tools/zig/zig.exe cc -O2 -o build/custom_icon_native.exe tools/tests/custom_icon_native.c -lole32 -lshlwapi -luser32 -lkernel32
& build/custom_icon_native.exe
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/tests/NotificationStackSafety/run-ui-probe.ps1 -Label custom-icon
```

`build-shell.ps1` 只编译与签名：不注册包、不重启 Explorer、不创建或导入证书、不复用安装版旧 DLL。需要已经存在的项目签名证书；构建目录按次保留，方便排查。

隔离测试使用临时文件夹和替代 Shell 调用，UI 检查不会打开真实文件选择器或启动主程序后台服务。界面探针覆盖打开不自动选择、取消保留窗口、重复选择防护、真实 ICO 预览、成功/部分失败/失败排版和深浅主题。菜单入口已在上一安装版确认；新版界面仍需覆盖安装后检查真实文件选择器及图标刷新表现。
