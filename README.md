# EasyDock

EasyDock 是一款为 Windows 桌面打造的原生图标 Dock。它常驻系统托盘，可通过右侧 Ctrl 双击或鼠标唤出，支持图标悬停放大、点击反馈、拖动排序、从资源管理器拖入项目、多种背景外观以及开机自启。

EasyDock is a native Windows desktop dock built with C# / .NET 10 and WinUI 3. It stays in the tray, supports Right Ctrl double-tap or mouse summoning, hover magnification, click feedback, drag reordering, drag-and-drop from File Explorer, multiple backdrop styles, and optional auto-start.

![EasyDock 主界面](docs/dock.png)

![EasyDock 设置窗口](docs/settings.png)

![EasyDock 设置窗口（浅色主题）](docs/settings-light.png)

## 设计目标

- **原生、轻量**：使用 WinUI 3 与 Windows Composition 构建界面，安装包自带运行时，用户无需另装 .NET 或 Windows App SDK。
- **顺手的桌面操作**：键盘、鼠标、拖放和右键菜单都可用于管理常用应用与文件。
- **完全本地**：不要求账号，不联网，不采集遥测。图标、快捷方式副本、设置和日志只保存在本机用户目录。
- **可调外观**：明暗主题、圆角、图标尺寸、间距、悬停放大和多种背景模式可在设置窗口即时调整。

## 功能

### Dock 与交互

- 常驻托盘，左键托盘图标或再次运行程序可唤出 Dock；托盘的右键菜单可打开设置。
- 约 500ms 内连续轻按两次**右侧 Ctrl** 唤出 Dock；左 Ctrl 不触发。双击唤出在后台通过 Raw Input 监听。
- 唤出时 Dock 从屏幕下方向上弹出并置于最前；点击其他窗口失去焦点后收回，沉回桌面底层。
- 指针附近的图标会平滑放大，Dock 两侧同步腾出空间；移开后回弹。
- 点击图标先下沉变暗，再回升并启动。下沉幅度、时长均可调；幅度为 0 时关闭反馈并立即启动。
- 拖动 Dock 中的图标进行排序，释放后自动保存。
- 从资源管理器把 `.exe`、`.lnk` 或文件夹拖入 Dock 即可添加，最多 32 项。
- 右键 Dock 图标或 Dock 空白处，打开“添加”子菜单即可加入“此电脑”“回收站”或“新快捷方式”。“此电脑”和“回收站”是可直接打开系统位置的快捷方式；“新快捷方式”调用 Windows 创建快捷方式向导，并直接保存到 EasyDock 的快捷方式缓存，完成后自动加入 Dock。
- 右键 Dock 图标可将其移除或添加项目；空白处只显示“添加”和设置入口，空 Dock 也能直接添加。
- 右键图标时，该图标会略微缩小并变暗，菜单关闭后平滑恢复。右键“此电脑”额外提供“更多 → 管理／属性”，对应计算机管理和系统属性；右键“回收站”额外提供“清空回收站”，使用 Windows 原生的确认和清空流程。

### 外观

- **主题模式**：跟随系统、浅色、深色。Dock 与设置窗口一起切换；“跟随系统”会跟随 Windows 应用主题的变化。
- **Dock 圆角**：连续调节图标板的圆角。
- **背景模糊模式**：通透、壁纸模糊、实时模糊三档可选。
  - **通透**：关闭模糊，只保留 Dock 底色。
  - **壁纸模糊**：仅对当前 Windows 壁纸生成一张预计算位图，不包含桌面图标或窗口，固定 50% 强度且不可调整；生成完成后只复用该位图，不再截图、计算或更新。
  - **实时模糊**：强度可在 20%–100% 调整（20% 最轻，100% 最强）。Dock 停在桌面底层时会持续刷新桌面壁纸与桌面图标，动态壁纸也会实时更新，但不会把位于 Dock 层级上方的应用窗口采进模糊；被唤到前台后，才切换为实时采样实际合成屏幕背景。前台采集期间 Dock 自身会从画面中排除。
- **背景底色透明度**：单独调整主题底色的浓淡，不影响模糊层的深度。
- **Dock 大小与放大**：图标尺寸、图标间距、悬停放大系数、悬停时是否向两侧腾空。
- **点击反馈**：下沉／变暗幅度与回弹时长。
- **显示器与位置**：显示器和水平、垂直位置可调，提供底部居中、顶部居中、居中、底部等快捷预设。

### 图标与快捷方式

- 图标从 Windows Shell 的 Jumbo 图像列表获取，并以 256×256 原生 ARGB PNG 缓存，适配高 DPI 和悬停放大尺寸。Jumbo 获取失败时会逐级回退到系统图像列表或大图标接口。
- 添加 `.lnk` 时，完整快捷方式会复制到 EasyDock 的托管目录；删除原始桌面快捷方式后，Dock 项仍可正常启动。
- “此电脑”和“回收站”以 Shell 命名空间链接的形式保存在托管目录，图标和打开行为均由 Windows 提供，不依赖桌面快捷方式；“新快捷方式”由系统向导直接在托管目录中生成。
- 缓存缺失或源快捷方式发生变化时会重新提取图标；低分辨率回退结果不会写入高分辨率缓存。

### 配置与数据

- 设置修改即时生效并自动保存。
- 支持导出、导入完整配置；导出的 JSON 包含全部设置和有序图标列表。
- 支持打开数据目录、恢复默认设置以及清空全部数据。
- 状态文件损坏时自动回退到最近一次成功保存的备份。

## 系统要求

- Windows 10 版本 1809（内部版本 17763）或更高版本，x64。
- 背景模糊需要 Windows 10 版本 2004（内部版本 19041）或更高版本。
- 为当前用户安装，无需管理员权限；安装目录须为当前用户可写的目录。

## 下载与安装

请从 [GitHub Releases](https://github.com/myqf1205/EasyDock/releases) 获取最新版本。每个发布页提供以下形式的产物，并由同一份应用输出打包，均不包含用户数据：

| 产物 | 说明 |
|---|---|
| `EasyDock-WinUI3-Setup-<版本>.exe` | **推荐**。WinUI 3 安装向导，可选择安装目录、开机自启和安装后立即启动。 |
| `EasyDock-Setup-<版本>.exe` | 标准 Inno Setup 安装程序，适合静默安装或命令行部署。 |
| `EasyDock-<版本>-portable-win-x64.zip` | 绿色版，解压后直接运行，无需安装。 |

版本号、更新内容、校验值与安装包以对应的 Release 页面为准。

### WinUI 3 安装向导（推荐）

1. 运行 `EasyDock-WinUI3-Setup-<版本>.exe`。
2. 选择安装目录。默认是 `%LOCALAPPDATA%\Programs\EasyDock`，也可以浏览其他可写位置。
3. 按需勾选“登录 Windows 后自动启动 EasyDock”和“安装完成后立即启动 EasyDock”，然后点击“安装”。
4. 完成后点击“完成”。开始菜单会创建 EasyDock 快捷方式与卸载入口。

检测到已有安装时，向导默认沿用原安装目录并保留用户数据。安装向导为单文件 WinUI 3 程序，首次启动需要可写的临时目录来展开运行时。

### 标准安装程序

交互安装：运行 `EasyDock-Setup-<版本>.exe`，按中文向导操作。完成页可勾选立即启动和开机自启。

静默安装示例：

```powershell
.\EasyDock-Setup-<版本>.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="D:\EasyDock"
```

静默安装不会自动启动 EasyDock。需要开机自启时，安装后执行：

```powershell
& "D:\EasyDock\EasyDock.exe" --enable-autostart
```

安装器使用固定 AppId `{C425BAF5-2FAC-4E0E-B77B-1D7169D19803}`；同一 AppId 的后续版本可原位升级，沿用安装位置并保留用户数据。

### 绿色版

解压 `EasyDock-<版本>-portable-win-x64.zip`，进入 `EasyDock` 文件夹并双击 `EasyDock.exe`。请保留整个文件夹，不能只复制可执行文件。绿色版不创建卸载项或快捷方式，数据仍保存在 AppData，不写入解压目录。

## 使用

- **启动**：Dock 从屏幕下方弹出并置顶；点击其他窗口后自动沉回桌面层。
- **唤出**：约 500ms 内连续轻按两次右侧 Ctrl；也可单击托盘图标，或再次运行 `EasyDock.exe` 唤出已有实例。
- **托盘**：左键唤出 Dock；右键打开设置。
- **悬停**：指针附近的图标平滑放大，Dock 两侧同步腾出空间；移开后回弹。
- **点击**：图标先下沉变暗，再回升并启动项目。
- **排序**：拖动 Dock 图标即可重排。
- **添加**：从资源管理器拖入 `.exe`、`.lnk` 或文件夹。
- **右键菜单**：右键图标会缩小变暗并弹出菜单，可移除、添加或打开 EasyDock 设置；右键 Dock 空白处也可打开“添加 → 此电脑／回收站／新快捷方式”。“此电脑”的“更多”中有“管理”和“属性”，“回收站”可直接“清空回收站”。

### 设置

设置窗口包含“基本”和“外观”两个标签页，修改即时生效并持久化。

- **基本**：开机自启、右 Ctrl 唤出说明与热键状态、配置文件与数据管理。
- **外观**：主题模式、Dock 圆角、背景模糊模式与强度、背景底色透明度、图标尺寸、间距、悬停放大系数、悬停腾空、点击反馈、显示器与位置。
- **底栏**：显示 Dock、仅恢复默认设置、退出 EasyDock。

背景模糊有三种模式：通透完全关闭模糊；壁纸模糊只用一张预计算壁纸图；实时模糊在桌面底层持续刷新壁纸与桌面图标（不含上层窗口），在前台实时采样实际合成屏幕，并可在 20%–100% 范围内调整强度。界面动画与设置窗口使用独立的合成帧时钟，跟随显示器刷新率；实时模糊采集在后台按其自身节奏运行，不限制界面刷新率。

## 数据与快捷方式

| 路径 | 内容 |
|---|---|
| `%LOCALAPPDATA%\EasyDock\state.json` | 当前设置与有序 Dock 图标列表 |
| `%LOCALAPPDATA%\EasyDock\state.json.bak` | 最近一次成功保存的备份 |
| `%LOCALAPPDATA%\EasyDock\easydock.log` | 诊断日志 |
| `%LOCALAPPDATA%\EasyDock\icon-cache\` | 图标缓存 |
| `%LOCALAPPDATA%\EasyDock\shortcuts\` | EasyDock 托管的快捷方式副本 |
| `%APPDATA%\EasyDock\config.json` | 导出的完整配置 |

- 如果默认数据目录不可写，应用会回退到可执行文件旁的 `data` 目录；`--data-dir` 可以显式指定数据目录。
- 状态在设置或图标列表变化时立即保存；主状态损坏时自动尝试从备份恢复。
- 导出配置保存为 JSON；导入时兼容旧格式并自动转换到当前设置模型。具体迁移说明记录在版本的 Release Notes 中。

## 升级与卸载

- 使用相同安装位置升级时，安装器会保留 `%LOCALAPPDATA%\EasyDock` 与 `%APPDATA%\EasyDock` 中的用户数据。
- 可在“设置 → 应用 → 已安装的应用”或开始菜单中运行卸载程序。卸载器会删除应用文件、快捷方式、卸载注册信息和开机自启项；用户数据默认保留。
- 如需彻底删除用户数据，请先导出配置，再删除 `%LOCALAPPDATA%\EasyDock` 和 `%APPDATA%\EasyDock`。绿色版可直接删除解压后的 `EasyDock` 文件夹，并按需删除这两个数据目录。

## 命令行

| 参数 | 说明 |
|---|---|
| `--data-dir <目录>` | 使用指定的数据目录 |
| `--add <路径>` | 启动时添加项目，可重复使用 |
| `--no-auto-summon` | 启动后停在桌面层，不自动唤出 |
| `--startup` | 登录启动模式，后台显示 Dock，不抢占前台 |
| `--enable-autostart` | 写入当前用户开机自启项后退出 |
| `--disable-autostart` | 删除当前用户开机自启项后退出 |
| `--open-settings` | 启动时打开设置窗口 |

## 行为说明

- **窗口层级**：Dock 在后台时为 `HWND_BOTTOM` 且不抢占激活；唤出时置顶并获得前台，失焦后收回。
- **高完整性启动**：若安装器或管理员上下文以 High 完整性启动 EasyDock，应用会通过资源管理器的原生 Medium 主令牌重新启动自身，使资源管理器拖入不受 UIPI 拦截，同时保留命令行参数。
- **高 DPI**：声明 PerMonitorV2；窗口像素按当前显示器 DPI 缩放。显示器变化时重新枚举显示器并自动回退到可用屏幕。
- **单实例**：同一数据目录同时只运行一个 EasyDock 实例。
- **资源与隐私**：图标、快捷方式副本、配置、状态和日志全部保存在本机；程序不包含联网功能。

## 构建

要求：.NET SDK 10、PowerShell、Inno Setup 7.1.1。首次还原需要 NuGet 访问。构建前退出正在运行的 EasyDock。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

构建输出到 `%LOCALAPPDATA%\Programs\EasyDockBuild\app`，并通过 `dist\app` 目录联接提供 `dist\app\EasyDock.exe`。实际运行文件位于正常完整性目录，避免工作区低完整性标签影响托盘与全局 Raw Input。

编译标准安装程序：

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe" .\installer\EasyDock.iss
```

编译 WinUI 3 安装向导（会内嵌标准安装程序作为静默后台）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\build-winui-installer.ps1
```

## 源码结构

| 路径 | 内容 |
|---|---|
| `EasyDock/` | 主应用（C#、.NET 10、WinUI 3 / Windows App SDK 2.7.2） |
| `EasyDock.Installer/` | WinUI 3 安装向导 |
| `installer/` | Inno Setup 脚本、WinUI 安装向导构建脚本、绿色版说明 |
| `dist/` | 安装程序、WinUI 安装向导、绿色版与开发用 `app` 联接 |
| `docs/` | 项目截图与图标缓存对照图 |

主要实现：`App.xaml.cs` 负责生命周期、单实例与开机自启；`DockWindow.xaml.cs` 负责交互、动画与窗口状态；`BackdropBlurRenderer.cs` 负责实时背景采集与模糊；`WallpaperBlurRenderer.cs` 负责壁纸模糊预计算；`UiFrameClock.cs` 负责按显示刷新率推进界面动画；`IconService.cs` 负责 256×256 图标提取和缓存；`ShortcutStore.cs` 负责快捷方式副本；`SettingsWindow.xaml.cs` 负责设置和配置导入导出；`TrayService.cs` 负责托盘与右 Ctrl Raw Input。

## 参与贡献

欢迎通过 [Issues](https://github.com/myqf1205/EasyDock/issues) 反馈问题或提出建议，也欢迎提交 Pull Request。提交前请确保项目可以正常构建，并说明复现步骤或改动内容。

## 许可

本项目采用 GNU General Public License v3.0，详见 [LICENSE](LICENSE)。

界面字体使用随程序分发的 HarmonyOS Sans SC；字体版权与许可条款见 [字体 LICENSE.txt](EasyDock/Assets/Fonts/LICENSE.txt)。

界面符号图标使用 WinUI 原生主题资源 `SymbolThemeFontFamily`，由系统在 Windows 11 上使用 Segoe Fluent Icons、在 Windows 10 上使用 Segoe MDL2 Assets 提供；程序不内置任何微软字体文件。
