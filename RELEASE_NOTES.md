# EasyDock v1.0.2-beta

Release date: 2026-12-24

EasyDock is a native Windows desktop dock built with C# / .NET 10 and WinUI 3. The `beta` suffix is part of the version number, not the product name.

EasyDock 是一款使用 C# / .NET 10 与 WinUI 3 原生打造的 Windows 桌面 Dock；`beta` 仅属于版本号，不是软件名称。

## Highlights / 更新内容

- **HarmonyOS Sans throughout**: the main Dock window, settings window and menus now use HarmonyOS Sans SC (Regular). The font is bundled unmodified with its license in the application folder, so it does not depend on fonts installed on the system. / 主界面、设置窗口和菜单统一使用 HarmonyOS Sans SC（Regular）；字体原样随程序内置并附许可，不依赖系统预装。
- **Larger settings tabs**: the “基本” and “外观” tab labels in Settings are increased from 12 px to 15 px. / 设置页“基本”和“外观”两个标签页标题由 12 px 调大到 15 px。
- **Consistent path text and font credit**: the configuration path no longer uses Consolas, and the Basic settings page carries the HarmonyOS Sans copyright notice. / 配置路径不再使用 Consolas，改为与界面一致；设置“基本”页显示 HarmonyOS Sans 版权声明。
- **Version update**: the application, WinUI 3 setup wizard, standard installer and portable package are now v1.0.2-beta. Existing installation directory and AppData settings are preserved on upgrade. / 应用、WinUI 3 安装向导、标准安装程序与绿色版版本统一更新为 v1.0.2-beta；升级保留原有安装目录与 AppData 数据。

## Release assets

| Asset | Size (bytes) | SHA-256 |
|---|---:|---|
| `EasyDock-WinUI3-Setup-1.0.2-beta.exe` | 167,989,438 | `5AB18E66D0109D20A1266088544435715F8A8F39C09D01B36A25C858F6284828` |
| `EasyDock-Setup-1.0.2-beta.exe` | 71,713,422 | `EA3CB6025F9B1A1E0D8B0A0828F6945B1C20F9645180304F61EDB49D89587BEF` |
| `EasyDock-1.0.2-beta-portable-win-x64.zip` | 100,901,197 | `A40015953791E1F5C1A6C1D83A89E5D8E21887E89CB9828A2FB38A0B1E9384C5` |

## Installation / 安装

1. Run `EasyDock-WinUI3-Setup-1.0.2-beta.exe` for the recommended WinUI 3 setup wizard. / 推荐运行 `EasyDock-WinUI3-Setup-1.0.2-beta.exe` 使用 WinUI 3 安装向导。
2. Choose an installation folder and optional auto-start / launch-after-install settings, then install. Existing settings and icons are kept when upgrading. / 选择安装目录，按需勾选开机自启与安装后立即启动；升级会保留原有设置和图标。
3. Or extract `EasyDock-1.0.2-beta-portable-win-x64.zip` and run `EasyDock.exe` from the `EasyDock` folder. / 也可解压绿色版并运行 `EasyDock` 文件夹中的 `EasyDock.exe`。

The installers are per-user and do not require administrator rights. The WinUI 3 setup is a single-file self-contained executable requiring a writable temporary directory on first launch. / 安装器为当前用户安装，无需管理员权限；WinUI 3 安装向导首次启动需要可写的临时目录。

## Notes / 注意事项

- User data lives in `%LOCALAPPDATA%\EasyDock` and `%APPDATA%\EasyDock`; it is not stored in the installation folder. / 用户数据位于 `%LOCALAPPDATA%\EasyDock` 和 `%APPDATA%\EasyDock`，不写入安装目录。
- The builds are unsigned; Windows SmartScreen may show a warning. Verify the SHA-256 values above after download. / 构建尚未代码签名，Windows SmartScreen 可能提示警告；下载后请核对上方 SHA-256。
- Usage, configuration and build instructions are in [README.md](README.md). / 使用、配置与构建说明见 [README.md](README.md)。
- HarmonyOS Sans is distributed under the HarmonyOS Sans Fonts License Agreement; the bundled notice is in [EasyDock/Assets/Fonts/LICENSE.txt](EasyDock/Assets/Fonts/LICENSE.txt). / HarmonyOS Sans 依 HarmonyOS Sans Fonts License Agreement 分发，随附声明见 [EasyDock/Assets/Fonts/LICENSE.txt](EasyDock/Assets/Fonts/LICENSE.txt)。
