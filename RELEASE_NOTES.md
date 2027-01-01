# EasyDock v1.1

Release date: 2027-01-01

EasyDock is a native Windows desktop dock built with C# / .NET 10 and WinUI 3. Version 1.1 is a stable release; the version number no longer uses a prerelease suffix.

EasyDock 是一款使用 C# / .NET 10 与 WinUI 3 原生打造的 Windows 桌面 Dock。本次为正式版，版本号不再带预览后缀。

## Highlights / 新增内容

- **Windows 11-style Settings**: the Settings window now uses a left NavigationView (基本 / 外观), grouped cards, large page titles, and consistent rows with an icon, title, description and right-aligned native control. Toggle switches, drop-downs and sliders keep all existing behavior and automation names. / 设置窗口重做为 Windows 11 设置风格：左侧“基本 / 外观”导航、分组卡片、大标题，以及“图标 + 标题/说明 + 右侧原生控件”的统一行布局；开关、下拉框和滑杆保留全部原有行为与自动化名称。
- **Animated page switching**: moving between Basic and Appearance fades and slides the pages vertically in the matching direction. Rapid switching is interrupt-safe, and the animation is skipped when Windows animations are disabled. / 基本与外观页面切换时按方向上下滑动并淡入淡出；快速连续切换不会卡住页面，Windows 关闭动画效果时会直接切换。
- **Native theme icons**: Settings and Dock context menus use WinUI's `SymbolThemeFontFamily` (Segoe Fluent Icons on Windows 11, automatically falling back to Segoe MDL2 Assets on Windows 10). All 11 Settings glyphs and 9 Dock-menu glyphs were verified in both system fonts; no Microsoft font files are bundled. / 设置和 Dock 右键菜单统一使用 `SymbolThemeFontFamily`（Windows 11 使用 Segoe Fluent Icons，Windows 10 自动回退到 Segoe MDL2 Assets）；设置页 11 个、Dock 菜单 9 个图标码位均已确认同时存在于两套系统字体，程序不内置微软字体。
- **Richer Dock context menus**: right-click a Dock icon or the capsule background to remove an item, open Settings, or use the Add submenu (此电脑 / 回收站 / 新快捷方式). This PC adds More → 管理 / 属性, and the Recycle Bin adds 清空回收站. Every menu item now has an icon, and the clicked Dock icon dims and shrinks slightly while its menu is open. / Dock 图标与空白处右键菜单现支持移除、添加“此电脑 / 回收站 / 新快捷方式”、管理、属性、清空回收站和设置；所有菜单项均带图标，菜单打开时被右键的 Dock 图标会缩小变暗，关闭后恢复。
- **Menu visibility and input fixes**: a desktop-layer Dock is temporarily raised to the foreground so its native menu is topmost, can be dismissed by losing focus or pressing Esc, and restores to the desktop layer when closed. The menu also uses the foreground backdrop while open, and the previous lingering input-blocking rectangle that could appear after a submenu closed has been removed. / 桌面层 Dock 打开右键菜单时会临时置于前台并置顶，原生菜单可正常失焦关闭或按 Esc 关闭，关闭后立即恢复桌面层；菜单打开期间也使用前台背景，并修复了之前关闭二级菜单后原区域可能留下透明输入遮挡的问题。
- **Live desktop-layer blur**: in 实时模糊 mode the desktop layer continuously follows the desktop shell through a DWM thumbnail. It includes animated wallpapers and desktop icons, refreshes without sampling application windows above the Dock, and uses the actual composited screen with Dock self-exclusion while in the foreground. / 实时模糊模式下，桌面层通过 DWM 桌面缩略图持续刷新动态壁纸和桌面图标，不采样位于 Dock 上方的应用窗口；进入前台后改为采样实际合成屏幕并排除 Dock 自身。
- **Launch stability**: launching Dock items is now completed outside XAML callbacks to avoid re-entrant XAML callback failures. / Dock 项目的启动已移出 XAML 回调执行，避免回调重入导致的崩溃。
- **Version update**: EasyDock, the WinUI 3 setup wizard, standard installer and portable package are now v1.1 (formal release, no suffix). Upgrading preserves the existing installation directory and AppData settings. / EasyDock、WinUI 3 安装向导、标准安装程序和绿色版统一更新为 v1.1 正式版（无后缀）；升级保留原有安装目录和 AppData 数据。

## Release assets

| Asset | Size (bytes) | SHA-256 |
|---|---:|---|
| `EasyDock-WinUI3-Setup-1.1.exe` | 168,032,862 | `EC649135A7C83D10E14BE5D7030886D4207D6027135A17DC9B8DAFA0DFE57D3B` |
| `EasyDock-Setup-1.1.exe` | 71,757,465 | `CBC0D80D669710DF331E55A13CD873C1DE9E86061E584C64294550D86B1F1D3E` |
| `EasyDock-1.1-portable-win-x64.zip` | 100,940,868 | `BB65EEB5D49F09BC3722A3D49D189656E26DDB2E1415F7FC51574F5D32A37653` |

## Installation / 安装

1. Run `EasyDock-WinUI3-Setup-1.1.exe` for the recommended WinUI 3 setup wizard. / 推荐运行 `EasyDock-WinUI3-Setup-1.1.exe` 使用 WinUI 3 安装向导。
2. Choose an installation folder and optional auto-start / launch-after-install settings, then install. Existing settings and icons are kept when upgrading. / 选择安装目录，按需勾选开机自启与安装后立即启动；升级会保留原有设置和图标。
3. Or extract `EasyDock-1.1-portable-win-x64.zip` and run `EasyDock.exe` from the `EasyDock` folder. / 也可解压绿色版并运行 `EasyDock` 文件夹中的 `EasyDock.exe`。

The installers are per-user and do not require administrator rights. The WinUI 3 setup is a single-file self-contained executable requiring a writable temporary directory on first launch. / 安装器为当前用户安装，无需管理员权限；WinUI 3 安装向导首次启动需要可写的临时目录。

## Notes / 注意事项

- User data lives in `%LOCALAPPDATA%\EasyDock` and `%APPDATA%\EasyDock`; it is not stored in the installation folder. / 用户数据位于 `%LOCALAPPDATA%\EasyDock` 和 `%APPDATA%\EasyDock`，不写入安装目录。
- The builds are unsigned; Windows SmartScreen may show a warning. Verify the SHA-256 values above after download. / 构建尚未代码签名，Windows SmartScreen 可能提示警告；下载后请核对上方 SHA-256。
- Usage, configuration and build instructions are in [README.md](README.md). / 使用、配置与构建说明见 [README.md](README.md)。
- HarmonyOS Sans is distributed under the HarmonyOS Sans Fonts License Agreement; the bundled notice is in [EasyDock/Assets/Fonts/LICENSE.txt](EasyDock/Assets/Fonts/LICENSE.txt). / HarmonyOS Sans 依 HarmonyOS Sans Fonts License Agreement 分发，随附声明见 [EasyDock/Assets/Fonts/LICENSE.txt](EasyDock/Assets/Fonts/LICENSE.txt)。
- Backdrop blur (including 实时模糊) requires Windows 10 version 2004 (build 19041) or later. On older supported Windows versions the rest of EasyDock still works, but the blur layer is unavailable. / 背景模糊（含实时模糊）需要 Windows 10 版本 2004（内部版本 19041）或更高版本；更低版本仍可使用 EasyDock 的其余功能，但无法渲染模糊层。
