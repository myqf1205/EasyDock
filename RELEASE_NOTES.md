# EasyDock v1.0.2-beta

Release date: 2026-12-24

EasyDock is a native Windows desktop dock built with C# / .NET 10 and WinUI 3. The `beta` suffix is part of the version number, not the product name.

EasyDock 是一款使用 C# / .NET 10 与 WinUI 3 原生打造的 Windows 桌面 Dock；`beta` 仅属于版本号，不是软件名称。

## Highlights / 更新内容

- **Smoother, mask-based live blur**: the backdrop is captured at a fixed full-window coordinate space and the rounded capsule is only an alpha mask over it. Hover expansion reveals more of the same blurred pixels instead of stretching or warping the background. Capture runs at about 30 fps on a background thread, the texture is rendered at 60% DIP resolution, and unchanged background frames are reused. The “背景模糊程度” slider still adjusts 0–40 DIP (default 20 DIP) and 0 stops capture and removes the blur layer completely. / 实时模糊改为固定窗口坐标的整幅模糊画面，圆角胶囊只作为遮罩显示需要的部分；悬停扩展时仅露出同一画面的更多区域，不再拉伸或扭曲。后台线程约 30 fps 捕获，纹理按 60% DIP 分辨率渲染，背景未变化时复用已有画面。“背景模糊程度”仍可在 0–40 DIP 调整（默认 20 DIP），0 会停止捕获并完全关闭模糊层。
- **Independent tint transparency**: “背景底色透明度” only fades the theme-colored glass tint, so lowering it no longer weakens the blur. Dragging either slider updates the Dock immediately. / “背景底色透明度”只调节与主题相配的底色浓淡，不再削弱模糊；拖动任一滑杆都会立即应用到 Dock。
- **Correct Z-order and clean motion**: at the desktop layer, windows in front of the Dock are excluded from the captured samples. Their covered regions are filled from adjacent unobstructed desktop pixels before blurring, so an upper window's colors cannot bleed into the Dock's backdrop. During pop-in and retract animations the blur layer is hidden and shown again only after the Dock settles, so the blurred backdrop no longer travels with the Dock. / Dock 位于桌面底层时，盖在它上面的窗口会被排除在采样之外；被遮挡区域在模糊前用邻近的无遮挡桌面像素补齐，上层窗口的颜色不会透入 Dock 背景。弹出和收起动画期间会隐藏模糊层，待 Dock 停稳后再显示，模糊底不再跟着 Dock 移动。
- **Dark / Light / Follow Windows themes**: a new 主题模式 control at the top of Appearance offers 跟随系统 (default), 浅色 and 深色. Dock and Settings switch together immediately; Follow Windows tracks live Windows app-theme changes and both the Dock and the settings page redraw in the matching palette. / “外观”页顶部新增“主题模式”：跟随系统（默认）、浅色、深色。Dock 与设置页会立即同步切换；“跟随系统”会实时跟随 Windows 的应用主题，并让 Dock 与设置页一起重绘为对应配色。
- **HarmonyOS Sans throughout**: the main Dock window, settings window and menus now use HarmonyOS Sans SC (Regular). The font is bundled unmodified with its license in the application folder, so it does not depend on fonts installed on the system. / 主界面、设置窗口和菜单统一使用 HarmonyOS Sans SC（Regular）；字体原样随程序内置并附许可，不依赖系统预装。
- **Larger settings tabs**: the “基本” and “外观” tab labels in Settings are increased from 12 px to 15 px. / 设置页“基本”和“外观”两个标签页标题由 12 px 调大到 15 px。
- **Consistent path text and font credit**: the configuration path no longer uses Consolas, and the Basic settings page carries the HarmonyOS Sans copyright notice. / 配置路径不再使用 Consolas，改为与界面一致；设置“基本”页显示 HarmonyOS Sans 版权声明。
- **Version update**: the application, WinUI 3 setup wizard, standard installer and portable package are now v1.0.2-beta. Existing installation directory and AppData settings are preserved on upgrade. / 应用、WinUI 3 安装向导、标准安装程序与绿色版版本统一更新为 v1.0.2-beta；升级保留原有安装目录与 AppData 数据。

## Release assets

| Asset | Size (bytes) | SHA-256 |
|---|---:|---|
| `EasyDock-WinUI3-Setup-1.0.2-beta.exe` | 167,995,582 | `8EF30B2B7A024051004D6EB46093146FE634ED5906692812EAAEA9B5E12C1910` |
| `EasyDock-Setup-1.0.2-beta.exe` | 71,719,960 | `A5DFB80ED793E69DB5B1C12FFDA54F6B04EB235EF8CD88CDB3278EF3B132AC05` |
| `EasyDock-1.0.2-beta-portable-win-x64.zip` | 100,915,824 | `93567ED1DD02330C9A8B2ACE3DA1F7C132DC8942A8B31CCCBFA05DE2CC3EFA1A` |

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
