# EasyDock v1.0.2-beta

Release date: 2026-12-25

EasyDock is a native Windows desktop dock built with C# / .NET 10 and WinUI 3. The `beta` suffix is part of the version number, not the product name.

EasyDock 是一款使用 C# / .NET 10 与 WinUI 3 原生打造的 Windows 桌面 Dock；`beta` 仅属于版本号，不是软件名称。

## Highlights / 更新内容

- **Three backdrop blur modes, with a zero-compute wallpaper option**: “背景模糊模式” offers 通透 (fully off: capture stops and no blur layer is drawn), 壁纸模糊 (wallpaper-only), and 实时模糊 (a desktop-layer snapshot at rest, actual composited foreground background sampled at about 30 fps while summoned). 壁纸模糊 reads only the active Windows wallpaper, lays it out for the selected display, and precomputes one blurred bitmap at a fixed 50% in the background. Once ready, it is reused as a single static image: no screen capture, no blur work, no 30 fps worker, no foreground/desktop icons, and its strength slider is locked and disabled. 实时模糊 keeps the adjustable 20%–100% strength (20% = 1 DIP, 100% = 20 DIP). Existing settings migrate automatically: 0 DIP becomes 通透, positive DIP becomes 实时模糊 with converted strength, and the former Desktop mode becomes 壁纸模糊. / “背景模糊模式”提供三档：通透（完全关闭，停止采集且不绘制模糊层）、壁纸模糊（仅壁纸）、实时模糊（静止时使用桌面层快照，唤到前台后按约 30 fps 采样实际合成背景）。壁纸模糊只读取当前 Windows 壁纸并按所选显示器的布局，在后台预先计算一张固定 50% 的壁纸模糊图；完成后只复用这一张静态位图，不再截图、不再计算模糊、没有 30 fps 工作线程，也不包含桌面图标或任何窗口，模糊滑杆锁定禁用。实时模糊继续保持 20%–100% 可调强度（20% = 1 DIP，100% = 20 DIP）。旧设置自动迁移：0 DIP 变为通透，正数变为实时模糊并换算强度，旧的 Desktop 模式变为壁纸模糊。
- **Responsive realtime blur without desktop-wide stalls**: in 实时模糊 mode, the backdrop is rendered on a screen-anchored canvas covering the Dock and its whole slide path, with the capsule silhouette as a GPU rounded-rectangle clip. While the Dock is summoned in front, live screen capture runs on an independent background schedule of about 30 fps at 60% DIP texture resolution and reuses unchanged frames. While the Dock rests on the desktop layer, the wallpaper and desktop icons are captured once for each explicit geometry/settings change and that single frame is reused: there is no continuous PrintWindow readback of the shell and no desktop-wide DWM serialization at 30 fps. WDA_EXCLUDEFROMCAPTURE stays on for the whole foreground session and is cleared when the Dock sinks, eliminating 30 Hz display-affinity toggling. UI animations and Settings still advance from the app-wide composition-frame clock at the display’s actual refresh rate. / 实时模糊模式下，背景在覆盖 Dock 及整条滑动路径的屏幕固定画布上计算，胶囊轮廓由 GPU 圆角裁剪。Dock 被唤到前台期间，屏幕采集在独立后台按约 30 fps 运行，纹理按 60% DIP 分辨率渲染并复用未变化画面；Dock 停在桌面层时，只在几何或设置实际变化时取一次桌面层快照（壁纸与桌面图标）并复用，不再持续用 PrintWindow 回读桌面壳，避免每 33 ms 与 DWM 串行造成整机卡顿。前台期间持续保持 WDA_EXCLUDEFROMCAPTURE，沉回桌面层时再恢复，消除每秒 30 次的显示亲和性切换。界面动画与设置仍由应用级合成帧时钟按显示器实际刷新率逐帧推进。
- **Independent tint transparency**: “背景底色透明度” only fades the theme-colored glass tint, so lowering it no longer weakens the blur. Dragging either slider updates the Dock immediately. / “背景底色透明度”只调节与主题相配的底色浓淡，不再削弱模糊；拖动任一滑杆都会立即应用到 Dock。
- **True layer-aware sources, including desktop icons**: in 实时模糊 mode, the desktop-layer snapshot contains wallpaper and desktop icons only and never samples application windows above the Dock. When summoned to the foreground, EasyDock switches to the actual composited screen background. Pop-in and retract keep the screen-anchored canvas registered with the animated Dock, so the blur stays visible throughout motion without neighbour-fill approximations. Desktop snapshot capture uses the root shell rendering and crops the exact screen rectangle behind the Dock, so the wallpaper and icons remain aligned with their real positions. 壁纸模糊 does not use this capture path at all; its single precomputed bitmap contains only the wallpaper. / 实时模糊模式下，桌面层快照只包含壁纸与桌面图标，不会把上方应用窗口采样进来；双击进入前台后改用实际的前台合成背景。弹出和收起过程中，屏幕固定画布与移动的 Dock 保持对齐，因此模糊全程可见，不使用相邻像素补齐等近似处理。桌面层从完整桌面画面中截取 Dock 背后对应的屏幕区域，壁纸和桌面图标始终与真实位置对齐。壁纸模糊完全不使用这条采集链路，其单张预计算位图只包含壁纸。
- **Dark / Light / Follow Windows themes**: a new 主题模式 control at the top of Appearance offers 跟随系统 (default), 浅色 and 深色. Dock and Settings switch together immediately; Follow Windows tracks live Windows app-theme changes and both the Dock and the settings page redraw in the matching palette. / “外观”页顶部新增“主题模式”：跟随系统（默认）、浅色、深色。Dock 与设置页会立即同步切换；“跟随系统”会实时跟随 Windows 的应用主题，并让 Dock 与设置页一起重绘为对应配色。
- **HarmonyOS Sans throughout**: the main Dock window, settings window and menus now use HarmonyOS Sans SC (Regular). The font is bundled unmodified with its license in the application folder, so it does not depend on fonts installed on the system. / 主界面、设置窗口和菜单统一使用 HarmonyOS Sans SC（Regular）；字体原样随程序内置并附许可，不依赖系统预装。
- **Larger settings tabs**: the “基本” and “外观” tab labels in Settings are increased from 12 px to 15 px. / 设置页“基本”和“外观”两个标签页标题由 12 px 调大到 15 px。
- **Consistent path text and font credit**: the configuration path no longer uses Consolas, and the Basic settings page carries the HarmonyOS Sans copyright notice. / 配置路径不再使用 Consolas，改为与界面一致；设置“基本”页显示 HarmonyOS Sans 版权声明。
- **Version update**: the application, WinUI 3 setup wizard, standard installer and portable package are now v1.0.2-beta. Existing installation directory and AppData settings are preserved on upgrade. / 应用、WinUI 3 安装向导、标准安装程序与绿色版版本统一更新为 v1.0.2-beta；升级保留原有安装目录与 AppData 数据。

## Release assets

| Asset | Size (bytes) | SHA-256 |
|---|---:|---|
| `EasyDock-WinUI3-Setup-1.0.2-beta.exe` | 167,987,902 | `D8969D151F334B1E7252017CB6411C02CC962C0E904DF094DAB7FC7165EE4A4D` |
| `EasyDock-Setup-1.0.2-beta.exe` | 71,712,039 | `206EEAF7B8042D5722C94C77775068D825B9FD3B50B370726C5D44ABC1902DD0` |
| `EasyDock-1.0.2-beta-portable-win-x64.zip` | 100,921,630 | `D71F10BF55FE1028A8F3E827CA08646FAF21B5E750C6B8D909328CD3E3420CCE` |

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
