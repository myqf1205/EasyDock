# EasyDock v1.0.2-beta

Release date: 2026-12-24

EasyDock is a native Windows desktop dock built with C# / .NET 10 and WinUI 3. The `beta` suffix is part of the version number, not the product name.

EasyDock 是一款使用 C# / .NET 10 与 WinUI 3 原生打造的 Windows 桌面 Dock；`beta` 仅属于版本号，不是软件名称。

## Highlights / 更新内容

- **Live adjustable backdrop blur**: Dock now captures the desktop immediately behind its capsule and renders a real-time frosted-glass blur of the actual background. The new “背景模糊程度” slider in Appearance adjusts the blur radius from 0 to 40 DIP (default 20 DIP); setting it to 0 stops capture and completely removes the blur layer. / Dock 新增实时背景模糊：捕获胶囊背后的桌面并实时渲染磨砂模糊。“外观”页新增“背景模糊程度”滑杆，可在 0–40 DIP 调整（默认 20 DIP）；设为 0 会停止采集并完全关闭模糊层。
- **Independent tint transparency**: “背景底色透明度” now only fades the dark glass tint, so lowering it no longer weakens the blur. Drag either slider to update the Dock immediately. Blur capture and blurring run on a background worker to keep the UI responsive, and unchanged background frames are reused. / “背景底色透明度”现在只调节深色底色的浓淡，不再削弱模糊；拖动两个滑杆都会立即应用到 Dock。捕获与模糊在后台线程执行以保持界面流畅，背景未变化时复用已有画面。
- **HarmonyOS Sans throughout**: the main Dock window, settings window and menus now use HarmonyOS Sans SC (Regular). The font is bundled unmodified with its license in the application folder, so it does not depend on fonts installed on the system. / 主界面、设置窗口和菜单统一使用 HarmonyOS Sans SC（Regular）；字体原样随程序内置并附许可，不依赖系统预装。
- **Larger settings tabs**: the “基本” and “外观” tab labels in Settings are increased from 12 px to 15 px. / 设置页“基本”和“外观”两个标签页标题由 12 px 调大到 15 px。
- **Consistent path text and font credit**: the configuration path no longer uses Consolas, and the Basic settings page carries the HarmonyOS Sans copyright notice. / 配置路径不再使用 Consolas，改为与界面一致；设置“基本”页显示 HarmonyOS Sans 版权声明。
- **Version update**: the application, WinUI 3 setup wizard, standard installer and portable package are now v1.0.2-beta. Existing installation directory and AppData settings are preserved on upgrade. / 应用、WinUI 3 安装向导、标准安装程序与绿色版版本统一更新为 v1.0.2-beta；升级保留原有安装目录与 AppData 数据。

## Release assets

| Asset | Size (bytes) | SHA-256 |
|---|---:|---|
| `EasyDock-WinUI3-Setup-1.0.2-beta.exe` | 167,990,974 | `8080AEB99E8946D047B634FAC81B01E9D714790C44A159D280C65FD932ACCC2A` |
| `EasyDock-Setup-1.0.2-beta.exe` | 71,715,278 | `2FFCA2D494833E11E4081D4D0ACB55D1C56C8FC7B0DB88DAD5ED900EFADCBC2D` |
| `EasyDock-1.0.2-beta-portable-win-x64.zip` | 100,911,064 | `8CC700FDEB6286274EA81216D5626244AFD6534D714D6947AC579C1BE2EA61D2` |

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
- Real-time backdrop blur requires Windows 10 version 2004 (build 19041) or later. On older supported Windows versions the rest of EasyDock still works, but the blur layer is unavailable. / 实时背景模糊需要 Windows 10 版本 2004（内部版本 19041）或更高版本；更低版本仍可使用 EasyDock 的其余功能，但无法渲染模糊层。
