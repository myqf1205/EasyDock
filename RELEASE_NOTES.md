# EasyDock v1.0.1-beta

Release date: 2026-12-24

EasyDock is a native Windows desktop dock built with C# / .NET 10 and WinUI 3. Version **v1.0.1-beta** is the first release under the final EasyDock name. The beta identifier is part of the version number only.

EasyDock 是一款使用 C# / .NET 10 与 WinUI 3 原生打造的 Windows 桌面 Dock。**v1.0.1-beta** 是以最终产品名 EasyDock 发布的第一个版本；`beta` 仅属于版本号，不是软件名称。

## Highlights / 更新内容

- **Unified EasyDock identity**: application, executables, installer titles, shortcuts, startup entry, installation directory, and AppData directories consistently use EasyDock. / 产品名称、可执行文件、安装器、快捷方式、开机启动项及数据目录统一为 EasyDock。
- **256×256 native icon cache**: icons are read from the Windows Shell Jumbo image list for crisp rendering at high DPI and with hover magnification. / 图标从 Shell Jumbo 图像列表提取并以 256×256 缓存，在高 DPI 与悬停放大时保持清晰。
- **Two installers and a portable build**: a WinUI 3 setup wizard (recommended), the standard Inno Setup installer, and a portable ZIP share the same application payload. / 提供 WinUI 3 安装向导（推荐）、标准 Inno Setup 安装程序与绿色版，三者使用同一份应用载荷。
- **Drag-and-drop at any launch integrity**: when started from an elevated context, EasyDock re-launches itself with Explorer's native Medium token so drag-in from File Explorer is not blocked by UIPI. / 即使由管理员上下文启动，也会通过资源管理器的原生 Medium 令牌重新启动，避免资源管理器拖入被 UIPI 拦截。
- **Refined settings experience**: WinUI 3 TabView with Basic and Appearance pages; live settings for auto-start, Dock size, spacing, magnification, hover expansion, click feedback, display, position, corner radius, and background transparency. / 设置窗口使用 WinUI 3 TabView 的“基本”和“外观”标签页，可实时调整开机自启、Dock 大小、间距、放大、悬停腾空、点击反馈、显示器、位置、圆角与背景透明度。
- **Managed shortcuts and resilient state**: `.lnk` files are copied into EasyDock's AppData folder, state is saved immediately with a backup, and icon caches are versioned. / `.lnk` 由 EasyDock 在 AppData 中托管，状态即时保存并保留备份，图标缓存带版本管理。

## Release assets

| Asset | Size (bytes) | SHA-256 |
|---|---:|---|
| `EasyDock-WinUI3-Setup-1.0.1-beta.exe` | 163,139,264 | `53BDDECBBCD75F5939EEAD4DE99FF24711C1FE4356B7C457864798EC59831CCA` |
| `EasyDock-Setup-1.0.1-beta.exe` | 66,863,648 | `CDFD026A90F979202A61A7921657E63AA7983C5D5FB034989B33736BB23282E2` |
| `EasyDock-1.0.1-beta-portable-win-x64.zip` | 95,334,479 | `4670A82AEA6CD70D44922E07E5CACAEAD39F35D1DD60B1718697442BFC290B99` |

## Installation / 安装

1. Download `EasyDock-WinUI3-Setup-1.0.1-beta.exe` for the recommended WinUI 3 setup wizard. / 推荐下载并运行 `EasyDock-WinUI3-Setup-1.0.1-beta.exe`。
2. Choose an installation folder and optional auto-start / launch-after-install settings, then install. / 选择安装目录，按需勾选开机自启与安装后立即启动。
3. Or extract `EasyDock-1.0.1-beta-portable-win-x64.zip` and run `EasyDock.exe` from the `EasyDock` folder. / 也可解压绿色版并运行 `EasyDock` 文件夹中的 `EasyDock.exe`。

The installers are per-user and do not require administrator rights. The WinUI 3 setup is a single-file self-contained executable requiring a writable temporary directory on first launch.

安装器为当前用户安装，无需管理员权限。WinUI 3 安装向导为单文件自包含程序，首次启动需要可写临时目录。

## Notes / 注意事项

- User data lives in `%LOCALAPPDATA%\EasyDock` and `%APPDATA%\EasyDock`; it is not stored in the installation folder. / 用户数据位于 `%LOCALAPPDATA%\EasyDock` 和 `%APPDATA%\EasyDock`，不写入安装目录。
- The builds are unsigned; Windows SmartScreen may show a warning. Verify the SHA-256 values above after download. / 构建尚未代码签名，Windows SmartScreen 可能提示警告；下载后请核对上方 SHA-256。
- Full usage, configuration, build instructions, and checksums are in [README.md](README.md). / 完整使用说明、配置、构建方法与校验值见 [README.md](README.md)。
