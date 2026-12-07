# 文件夹标记 · FolderMarker

3.0 是 WinUI 3 + 原生 shell 扩展的重写版。当前功能、使用方式、运行逻辑、安装权限、共享盘同步及验证边界见 [功能与逻辑说明](docs/功能与逻辑说明.md)（2026-12-07 核对）。

迁移过程、历史构建和修复记录见 [README-3.0.md](README-3.0.md)，其中早期状态不代表当前实现。

当前版本：`3.0.0`。项目文件为 `FolderMarker.csproj`，主程序为 `FolderMarker.exe`，独立卸载入口为 `Uninstall.exe`。项目名和程序文件名不再附加版本数字，版本号通过产品信息和安装包文件名区分。

主目录各文件夹装的内容、用途、主要子目录和关键文件见 [项目目录说明](docs/项目目录说明.md)。其中也区分了正式源码、资源、工具、构建输出、签名材料和历史验证资料。

2.x（WPF 管理台）的源码与文档保留在 [旧版归档](../archive/FolderMarker-v2.4.9-WPF/README.md)。早期 WinUI 原型和历史整理工具也位于 `../archive/`，目录映射见 [工作区说明](../README.md)。

在本目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\build_all.ps1` 可构建程序、原生菜单扩展和安装包；只编译程序使用 `tools\build.ps1`。构建过程不安装或注册程序。
