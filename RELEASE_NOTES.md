# EasyDock v1.0.2-beta

Release date: 2026-12-24

EasyDock is a native Windows desktop dock built with C# / .NET 10 and WinUI 3. The `beta` suffix is part of the version number, not the product name.

EasyDock 是一款使用 C# / .NET 10 与 WinUI 3 原生打造的 Windows 桌面 Dock；`beta` 仅属于版本号，不是软件名称。

## Highlights / 更新内容

- **Three backdrop blur modes**: “背景模糊模式” now offers 通透 (fully off: capture stops and no blur layer is drawn), 模糊 (desktop layer only — wallpaper and desktop icons, never foreground windows or the live composited screen), and 实时模糊 (the previous layer-aware behavior: desktop layer while at rest, actual composited foreground background when summoned). The strength slider now runs 20%–100% in 5% steps, mapping linearly to the previous 1–20 DIP sigma (20% = 1 DIP, 100% = 20 DIP); the old 0 endpoint is gone. Existing settings migrate automatically: 0 DIP becomes 通透, any positive DIP becomes 实时模糊 with its strength converted to percent (the previous 1 DIP becomes 20%). / “背景模糊模式”现提供三档：通透（完全关闭，停止采集且不绘制模糊层）、模糊（仅使用桌面层，即壁纸和桌面图标，不采样前台窗口或合成屏幕）、实时模糊（此前行为：静止时使用桌面层，唤到前台后改用实际合成背景）。模糊程度滑杆改为 20%–100%，每档 5%，对应原先 1–20 DIP 的模糊强度（20% = 1 DIP，100% = 20 DIP），不再提供 0。旧设置自动迁移：0 DIP 对应通透，大于 0 的数值转为实时模糊并换算成百分比（原有 1 DIP 会显示为 20%）。
- **Smoother blur and uncapped UI refresh**: whenever either blur mode is active, the backdrop is rendered on a screen-anchored canvas covering the Dock and its whole slide path. The capsule silhouette is a GPU rounded-rectangle composition clip, so the blurred pixels never move, scale or stretch with the Dock. Backdrop capture remains on an independent background schedule of about 30 fps at 60% DIP texture resolution and reuses unchanged frames. UI animations and the Settings window no longer run from fixed-rate dispatcher timers: they advance from the app-wide composition-frame clock at the display’s actual refresh rate, independent of the 30 fps blur cadence. / 开启任一种模糊后，背景仍在覆盖 Dock 及整条滑动路径的屏幕固定画布上计算，胶囊轮廓由 GPU 圆角裁剪，模糊像素不会随 Dock 移动、缩放或拉伸。模糊采集保持独立的后台约 30 fps 节奏，纹理按 60% DIP 分辨率渲染并复用未变化画面；界面动画和设置窗口则不再由固定间隔的调度器计时器驱动，而由应用级合成帧时钟按显示器实际刷新率逐帧推进，与模糊的 30 fps 节奏解耦。
- **Independent tint transparency**: “背景底色透明度” only fades the theme-colored glass tint, so lowering it no longer weakens the blur. Dragging either slider updates the Dock immediately. / “背景底色透明度”只调节与主题相配的底色浓淡，不再削弱模糊；拖动任一滑杆都会立即应用到 Dock。
- **True layer-aware blur, including desktop icons**: in the desktop layer EasyDock captures the live desktop window itself (wallpaper and desktop icons) and never samples application windows above it. In 实时模糊 mode, when summoned to the foreground it switches to the real composited screen background instead; 模糊 mode deliberately keeps the desktop layer even in front. Pop-in and retract keep the screen-anchored canvas updating in the background while its rounded clip follows the animated Dock, so the blur stays visible throughout motion without neighbour-fill approximations. Desktop capture uses the root shell rendering and crops the exact screen rectangle behind the Dock, so the wallpaper and icons remain aligned with their real positions. / Dock 位于桌面底层时直接捕获桌面窗口的实时内容（包括壁纸与桌面图标），不会把上方应用窗口采样进来；“实时模糊”在双击进入前台后使用实际的前台合成背景，“模糊”则在前台也保持仅使用桌面层。弹出和收起过程中，屏幕固定画布继续在后台更新，圆角裁剪跟随移动的 Dock，因此模糊全程可见，不再使用相邻像素补齐等近似处理。桌面层从完整桌面画面中截取 Dock 背后对应的屏幕区域，壁纸和桌面图标始终与真实位置对齐。
- **Dark / Light / Follow Windows themes**: a new 主题模式 control at the top of Appearance offers 跟随系统 (default), 浅色 and 深色. Dock and Settings switch together immediately; Follow Windows tracks live Windows app-theme changes and both the Dock and the settings page redraw in the matching palette. / “外观”页顶部新增“主题模式”：跟随系统（默认）、浅色、深色。Dock 与设置页会立即同步切换；“跟随系统”会实时跟随 Windows 的应用主题，并让 Dock 与设置页一起重绘为对应配色。
- **HarmonyOS Sans throughout**: the main Dock window, settings window and menus now use HarmonyOS Sans SC (Regular). The font is bundled unmodified with its license in the application folder, so it does not depend on fonts installed on the system. / 主界面、设置窗口和菜单统一使用 HarmonyOS Sans SC（Regular）；字体原样随程序内置并附许可，不依赖系统预装。
- **Larger settings tabs**: the “基本” and “外观” tab labels in Settings are increased from 12 px to 15 px. / 设置页“基本”和“外观”两个标签页标题由 12 px 调大到 15 px。
- **Consistent path text and font credit**: the configuration path no longer uses Consolas, and the Basic settings page carries the HarmonyOS Sans copyright notice. / 配置路径不再使用 Consolas，改为与界面一致；设置“基本”页显示 HarmonyOS Sans 版权声明。
- **Version update**: the application, WinUI 3 setup wizard, standard installer and portable package are now v1.0.2-beta. Existing installation directory and AppData settings are preserved on upgrade. / 应用、WinUI 3 安装向导、标准安装程序与绿色版版本统一更新为 v1.0.2-beta；升级保留原有安装目录与 AppData 数据。

## Release assets

| Asset | Size (bytes) | SHA-256 |
|---|---:|---|
| `EasyDock-WinUI3-Setup-1.0.2-beta.exe` | 167,999,678 | `BD63D8277DECC5DE35035FAA086077E48CC3D444303756643530B9EF074E0302` |
| `EasyDock-Setup-1.0.2-beta.exe` | 71,723,719 | `1FD5BCF1103A0B17FA9619D5C6B508570A5F066C2DE96B940219FBB275BB435C` |
| `EasyDock-1.0.2-beta-portable-win-x64.zip` | 100,916,455 | `2FDF67C34BB8513C46210B95B66FA9C04D39274730E78755C48A90D36ECB5C80` |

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
- Backdrop blur (including 实时模糊) requires Windows 10 version 2004 (build 19041) or later. On older supported Windows versions the rest of EasyDock still works, but the blur layer is unavailable. / 背景模糊（含实时模糊）需要 Windows 10 版本 2004（内部版本 19041）或更高版本；更低版本仍可使用 EasyDock 的其余功能，但无法渲染模糊层。
