# EasyDock Alpha

**English** — EasyDock Alpha is a native desktop dock for Windows 10/11, built in C# on .NET 10 with WinUI 3 and Windows App SDK 2.7.2. It floats at the screen edge without a window frame, magnifies icons under the pointer with spring physics, gives tactile click feedback, and comes back to the foreground when you double-tap Right Ctrl. Dock size, icon spacing, magnification, hover expansion, position, corner radius, click feedback, startup, and JSON configuration import/export are all live-adjustable in a native WinUI 3 settings window. A true WinUI 3 setup wizard, a classic Inno Setup installer, and a portable zip are provided.

**中文** — EasyDock Alpha 是一款用 C# / .NET 10 + WinUI 3（Windows App SDK 2.7.2）原生打造的 Windows 10/11 桌面 Dock。它无边框地停在屏幕边缘，鼠标悬停时图标以弹簧动画放大，点击有下沉回弹反馈，快速双击右 Ctrl 即可把 Dock 唤到前台。Dock 大小、图标间距、放大系数、悬停腾空、位置、圆角、点击反馈、开机自启以及 JSON 配置导入导出，都能在原生 WinUI 3 设置窗口中实时调整。项目提供真正的 WinUI 3 安装向导、经典 Inno Setup 安装器与绿色版 zip。

![EasyDock Alpha running on Windows 11](docs/screenshot.png)

## Features / 功能

**English**

- **Native WinUI 3 UI** — the Dock, settings window, and the WinUI 3 setup wizard are built with WinUI 3 XAML / Windows App SDK. No WinForms, WPF, Electron, or web UI.
- **Spring hover magnification** — icons near the pointer grow with spring physics; peak magnification is adjustable from 1.0× to 2.5×.
- **Hover expansion** — an optional mode that widens the Dock capsule and pushes neighbouring icons aside, so magnified icons get extra room. Toggle it in Settings.
- **Tactile click feedback** — press-down, dim, hold, and spring-back animation; the app launches after the animation completes.
- **Right Ctrl double-tap** — global background hotkey via Raw Input. Left Ctrl and key chords do not trigger it.
- **Reorder and drag-in** — drag icons to reorder; drop `.exe`, `.lnk`, or folders onto the Dock to add them (up to 32 items).
- **Live settings** — Dock size 32–84 DIP, icon spacing 2–48 DIP, magnification 1.0–2.5×, position, corner radius 0–48°, click feedback, hover expansion switch.
- **Config and startup** — auto-start toggle, JSON export/import of all settings and the ordered icon list at `%APPDATA%\EasyDockAlpha\config.json`, and a confirmed “reset to defaults and clear all data” action.
- **Two installers** — a classic Inno Setup 7.1.1 wizard (Windows 11 style) and a real **WinUI 3 setup wizard** that drives the same Inno backend silently. Both have a stable AppId and upgrade in place without touching AppData.
- **Portable build** — unzip and run `EasyDock.Alpha.exe`; no installation or admin rights required.

**中文**

- **原生 WinUI 3 界面**：Dock、设置窗口以及 WinUI 3 安装向导都使用 WinUI 3 XAML / Windows App SDK 构建，没有 WinForms、WPF、Electron 或网页界面。
- **弹簧悬停放大**：指针附近的图标以弹簧动画放大，最大倍率可在 1.0×–2.5× 之间调整。
- **悬停腾空**：可选开关；悬停放大时 Dock 胶囊向两侧展开、相邻图标依次让位，放大后的图标不会互相挤在一起。
- **点击反馈**：按下后下沉变暗、短暂停驻、弹簧回升；动画结束后才启动应用。
- **右 Ctrl 双击唤出**：用 Raw Input 做全局后台监听；左 Ctrl、组合键都不会触发。
- **排序与拖入**：拖动图标重新排序；把 `.exe`、`.lnk` 或文件夹拖到 Dock 上即可添加（最多 32 项）。
- **实时设置**：Dock 大小 32–84 DIP、图标间距 2–48 DIP、放大系数 1.0–2.5×、位置、圆角 0–48°、点击反馈、悬停腾空开关。
- **配置与开机自启**：开机自启开关；在 `%APPDATA%\EasyDockAlpha\config.json` 导入/导出全部设置与有序图标列表；带确认的“还原默认设置（清空所有数据）”。
- **两个安装器**：经典 Inno Setup 7.1.1 安装器（Win11 风格）和真正的 **WinUI 3 安装向导**；后者后台仍用同一套 Inno 静默安装。两者使用固定 AppId，升级不会丢失 AppData 数据。
- **绿色版**：解压后直接运行 `EasyDock.Alpha.exe`，无需安装或管理员权限。

## Installers and portable build / 安装包与绿色版

Prebuilt binaries are distributed from the repository's **Releases** page. They are not committed to Git because the WinUI 3 single-file installer is larger than GitHub's normal file limit.

| Asset | Description |
|---|---|
| `EasyDock.Alpha-WinUI3-Setup-1.0.0.exe` | **Recommended.** Real WinUI 3 setup wizard (Fluent controls, Mica): choose the install path, set auto-start, launch after install. About 156 MB, single-file self-contained. |
| `EasyDock.Alpha-Setup-1.0.0.exe` | Classic Inno Setup 7.1.1 wizard using the built-in Windows 11 style. |
| `EasyDock.Alpha-1.0.0-portable-win-x64.zip` | Portable build. Extract and run `EasyDock.Alpha-1.0.0-portable\EasyDock.Alpha.exe`. |

![WinUI 3 setup wizard](docs/winui-installer.png)
![WinUI 3 setup complete](docs/winui-installer-done.png)
![Inno Setup finish page](docs/installer-finish.png)

> The builds are unsigned. Windows SmartScreen may show a warning until the binaries are code-signed.

See [RELEASE_NOTES.md](RELEASE_NOTES.md) for v1.0.0 asset names, sizes, and SHA-256 checksums.

## Using EasyDock / 使用

- Double-tap **Right Ctrl** (two clean taps within about 500 ms) to summon the Dock. Click another window and the Dock sinks back to the bottom.
- The tray icon summons the Dock on left click and opens Settings on right click.
- Drag icons past 7 DIP to reorder. Drop `.exe`, `.lnk`, or folders onto the Dock to add them. Right-click an icon to remove it or open Settings.
- **Hover expansion** (enabled by default) widens the capsule and shifts icons outward while magnification is active. Turn it off in Settings if you prefer fixed icon positions.
- **Export/import**: Settings → “配置文件与数据” → Export writes `%APPDATA%\EasyDockAlpha\config.json`; Import reads the same file and replaces settings and the icon list. The file contains all settings plus ordered icon paths, but not PNG icon data.
- **Clear all data**: Settings → “还原默认设置（清空所有数据）” resets all settings, removes icons, clears the icon cache and the AppData config file, and disables auto-start. The diagnostic log is kept. This cannot be undone.

## Data locations / 数据位置

| Path | Purpose |
|---|---|
| `%LOCALAPPDATA%\EasyDockAlpha\state.json` (+ `.bak`) | Runtime state and settings |
| `%LOCALAPPDATA%\EasyDockAlpha\easydock-alpha.log` | Diagnostic log |
| `%LOCALAPPDATA%\EasyDockAlpha\icon-cache\` | Cached icon PNGs |
| `%APPDATA%\EasyDockAlpha\config.json` | Exported/imported full configuration (settings + ordered icon paths) |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `EasyDock Alpha` | Auto-start registration (when enabled) |

Settings and configuration stay in AppData, separate from the installation directory. Upgrading or uninstalling keeps them; use Settings → “clear all data” when a full reset is wanted.

## Build / 构建

Tested with **Windows 11 24H2 x64**, **.NET SDK 10**, **Windows App SDK 2.7.2**, and **Inno Setup 7.1.1**. The app targets `net10.0-windows10.0.19041.0` and Windows 10 1809 or later.

```powershell
# 1. Publish the WinUI 3 app. Files go to %LOCALAPPDATA%\Programs\EasyDockAlpha\app;
#    dist\Alpha is recreated as a junction to that Medium-integrity directory.
.\build.ps1

# 2. Build the classic Inno Setup installer (requires Inno Setup 7.1.1).
& "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe" .\installer\EasyDockAlpha.iss

# 3. Build the WinUI 3 setup wizard. It embeds the Inno installer produced above.
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\build-winui-installer.ps1

# 4. Portable zip: copy dist\Alpha to "EasyDock.Alpha-1.0.0-portable",
#    add installer\README-portable.txt as README.txt, and zip the folder.
```

- `dist\`, `bin\`, and `obj\` are build outputs and are ignored by Git.
- `installer\APPID.txt` / `installer\EasyDockAlpha.iss` contain the **stable installer AppId**; do not change it between releases, or in-place upgrades and uninstall entries will break.
- The WinUI 3 installer is a single-file WinUI app: its EXE name must match its `AssemblyName` (`EasyDock.Alpha-WinUI3-Setup-1.0.0`). Renaming that EXE makes unpackaged XAML resource lookup fail.
- To build the WinUI 3 installer, first produce `dist\EasyDock.Alpha-Setup-1.0.0.exe` (the embedded backend). Inno Setup is not bundled in this repository.

## Repository layout / 目录结构

```
Alpha/            WinUI 3 application (Dock, Settings, services)
InstallerUi/      WinUI 3 setup wizard (single-file, embeds the Inno backend)
installer/        Inno Setup script, stable AppId, packaging helper, portable readme
docs/             Screenshots
build.ps1/.bat    App publish helper
```

The Dock itself is a transparent, borderless WinUI 3 `Window` with a custom `SystemBackdrop`; only the capsule area renders Desktop Acrylic. Right Ctrl is read by a hidden tray host via `RegisterRawInputDevices` (`RIDEV_INPUTSINK`), so it works while another window is in the foreground.

## Known limitations / 已知限制

- Currently x64 only, unpackaged (no MSIX / Microsoft Store package identity), and unsigned.
- Developed and tested on a single-display Windows 11 24H2 machine at 175% DPI. Multi-monitor and mixed-DPI setups are implemented but have not been thoroughly tested.
- The window is visually transparent outside the capsule, but transparent margins still intercept mouse clicks; they are not click-through.
- The WinUI 3 single-file installer is large (about 156 MB) because it bundles the Windows App SDK runtime and the embedded Inno setup. It extracts its runtime to `%TEMP%\.net` on first launch.
- Imported configurations store icon **paths**, not PNG images; icons are regenerated from their source paths on the current machine.

## Acknowledgements

Built with [.NET](https://dotnet.microsoft.com/), [WinUI 3 / Windows App SDK](https://learn.microsoft.com/windows/apps/windows-app-sdk/), and [Inno Setup](https://jrsoftware.org/isinfo.php).
