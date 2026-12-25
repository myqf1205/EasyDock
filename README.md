# EasyDock

EasyDock 是一款面向 Windows 桌面的图标 Dock。它常驻托盘，可用鼠标或右 Ctrl 双击唤出，支持图标放大、点击反馈、拖动排序、从资源管理器拖入项目，以及开机自启。

**English** — EasyDock is a native Windows desktop dock built with C# / .NET 10 and WinUI 3. It stays in the tray and can be summoned with the mouse or a double-tap of Right Ctrl. It supports hover magnification, click feedback, drag reordering, drag-in from File Explorer, auto-start, managed shortcuts, and JSON configuration.

当前版本：**v1.0.2-beta**

![EasyDock 主界面](docs/dock.png)

![EasyDock 设置窗口](docs/settings.png)

![EasyDock 设置窗口（浅色主题）](docs/settings-light.png)

## 下载

| 文件 | 说明 |
|---|---|
| [EasyDock-WinUI3-Setup-1.0.2-beta.exe](https://github.com/myqf1205/EasyDock/releases/download/v1.0.2-beta/EasyDock-WinUI3-Setup-1.0.2-beta.exe) | **推荐**。WinUI 3 安装向导，可选择安装目录、开机自启和安装后立即启动。 |
| [EasyDock-Setup-1.0.2-beta.exe](https://github.com/myqf1205/EasyDock/releases/download/v1.0.2-beta/EasyDock-Setup-1.0.2-beta.exe) | 标准 Inno Setup 安装程序，适合静默安装或命令行部署。 |
| [EasyDock-1.0.2-beta-portable-win-x64.zip](https://github.com/myqf1205/EasyDock/releases/download/v1.0.2-beta/EasyDock-1.0.2-beta-portable-win-x64.zip) | 绿色版，解压后直接运行，无需安装。 |

三个发布文件由同一份应用输出打包，均不包含用户数据，可从 [GitHub Releases](https://github.com/myqf1205/EasyDock/releases/tag/v1.0.2-beta) 下载。

### 校验值

| 文件 | 字节数 | SHA-256 |
|---|---:|---|
| `EasyDock-Setup-1.0.2-beta.exe` | 71,710,839 | `17EC5E5A2AE5FC447324EECF804CF30C04C24D370BF0CFD4DBAF9DC26C1871A5` |
| `EasyDock-WinUI3-Setup-1.0.2-beta.exe` | 167,986,878 | `479B63464297CEDEE82673190F037652BDB603A8059F97C812C3285D4DEE8F50` |
| `EasyDock-1.0.2-beta-portable-win-x64.zip` | 100,921,227 | `C4A0B559C833D19FE8ABDF51886C059B8D1E6F1F4BC4132764818197D9F98F8F` |

## 系统要求

- Windows 10 版本 1809（内部版本 17763）或更高版本，x64。
- 背景模糊（含实时模糊）需要 Windows 10 版本 2004（内部版本 19041）或更高版本；更低版本仍可使用其余功能，但无法渲染背景模糊。
- 运行时自包含，无需另行安装 .NET 或 Windows App SDK。
- 安装与正常运行不需要管理员权限；安装目录必须是当前用户可写的位置。

## 安装

### WinUI 3 安装向导（推荐）

1. 运行 `EasyDock-WinUI3-Setup-1.0.2-beta.exe`。
2. 选择安装目录。默认是 `%LOCALAPPDATA%\Programs\EasyDock`，也可以浏览其他可写目录。
3. 按需勾选“登录 Windows 后自动启动 EasyDock”和“安装完成后立即启动 EasyDock”，然后点击“安装”。
4. 完成后点击“完成”。开始菜单会创建 `EasyDock` 文件夹，包含 EasyDock 与卸载快捷方式。

检测到已有安装时，向导默认沿用原安装目录并保留用户数据。安装向导为单文件 WinUI 3 程序，首次启动需要可写的临时目录来展开运行时。

### 标准安装程序

交互安装：双击 `EasyDock-Setup-1.0.2-beta.exe`，按中文向导操作。完成页可勾选立即启动和开机自启。

静默安装示例：

```powershell
.\EasyDock-Setup-1.0.2-beta.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="D:\EasyDock"
```

静默安装不会自动启动 EasyDock。需要开机自启时，安装后执行：

```powershell
& "D:\EasyDock\EasyDock.exe" --enable-autostart
```

安装器使用固定 AppId `{C425BAF5-2FAC-4E0E-B77B-1D7169D19803}`；同一 AppId 的后续版本可原位升级，沿用安装位置并保留用户数据。

### 绿色版

解压 `EasyDock-1.0.2-beta-portable-win-x64.zip`，进入 `EasyDock` 文件夹并双击 `EasyDock.exe`。请保留整个文件夹，不能只复制 exe。绿色版不创建卸载项或快捷方式，数据仍保存在 AppData，不写入解压目录。

## 使用

- **启动**：Dock 从屏幕下方弹出并置顶；点击其他窗口后自动沉回桌面层。
- **唤出**：约 500ms 内连续轻按两次**右侧 Ctrl**。这是全局后台监听；左 Ctrl 不触发。也可单击托盘图标，或再次运行 `EasyDock.exe` 唤出已有实例。
- **托盘**：左键唤出 Dock；右键打开设置。
- **悬停**：指针附近的图标平滑放大，Dock 两侧同步腾出空间；移开后回弹。
- **点击**：图标先下沉并变暗，再回升并启动项目。下沉幅度和时长可调；幅度设为 0 时关闭反馈并立即启动。
- **排序**：拖动 Dock 中的图标即可重排，释放后自动保存顺序。
- **添加项目**：从资源管理器拖入 `.exe`、`.lnk` 或文件夹。最多 32 项，重复路径会忽略。
- **右键图标**：可从 Dock 移除，或打开 EasyDock 设置。

### 设置

设置窗口包含“基本”和“外观”两个标签页，修改即时生效并持久化。

- **基本**：开机自启、右 Ctrl 唤出说明与热键状态、配置文件与数据。
- **外观**：主题模式（跟随系统／浅色／深色，默认跟随系统）、Dock 圆角、背景模糊模式（通透／壁纸模糊／实时模糊，默认实时模糊）、背景模糊程度（仅实时模糊可调，20%–100%，默认 100%；20% 最轻、100% 最强，以 5% 为步进）、背景底色透明度、图标尺寸、间距、悬停放大系数、悬停腾空、点击反馈、显示器与位置。Dock 与设置页会同步切换主题；“跟随系统”会随 Windows 的浅色/深色模式变化实时更新。
- **背景模糊**：“通透”完全关闭并停止画面采集；“壁纸模糊”仅取当前 Windows 壁纸，按显示器的填充方式在首次使用时生成一张只含壁纸的模糊图，固定 50%，滑杆禁用且不可调整。生成完成后只复用这张位图，不再截图、不再运行模糊计算，也没有 30 fps 采集线程，桌面图标和任何窗口都不会进入这张图；“实时模糊”仍然从桌面层或前台合成画面实时采集，滑杆继续以 20%–100% 调整。实时模糊开启时，后台线程约 30 fps 在覆盖 Dock 及滑动路径的屏幕固定画布上计算模糊；胶囊轮廓由合成圆角裁剪按界面帧率跟随悬停、缩放和滑动，模糊画布本身不动，弹出与收起动画期间也不会隐藏、重来、移动或拉伸。界面动画（含设置窗口）使用独立的合成帧时钟，按显示器刷新率逐帧推进，不受模糊采集的 30 fps 节奏限制。底色透明度不影响模糊程度。
- **配置与数据**：导出配置、导入配置、打开配置文件夹、恢复默认设置、清空全部数据。
- **底栏**：显示 Dock、仅恢复默认设置、退出 EasyDock。

版本号显示在设置窗口标题栏的版本徽标中，为 `v1.0.2-beta`。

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
- 导入或导出配置使用 `Format=EasyDock.Config`、`Version=2`，包含全部设置和有序图标列表。仍可导入旧版 `Version=1` 配置：旧的 `BackgroundBlur`（DIP）会换算为 20%–100% 的实时模糊程度并恢复对应模式（0 为通透，其余为实时模糊）。旧 `Version=2` 配置中的 `Desktop` 模式会迁移为新的固定 50% 壁纸模糊。

### 图标缓存

图标从 Windows Shell 的 Jumbo 图像列表获取，缓存为 **256×256** 原生 ARGB 图像，以版本化的 `v2-*.png` 保存。高分辨率缓存满足高 DPI 和悬停放大后的显示尺寸需求。若 Jumbo 获取失败，会逐级回退到系统图像列表或大图标接口；低分辨率回退结果不会写入高分辨率缓存。启动时会清理旧格式的低分辨率缓存。

![旧缓存与新缓存按实际显示尺寸比较](docs/icon-cache-resolution.png)

### 快捷方式副本

添加 `.lnk` 时，EasyDock 将完整快捷方式复制到 `%LOCALAPPDATA%\EasyDock\shortcuts\`，状态中只保存托管副本路径。删除原始桌面快捷方式后，Dock 中的图标和启动仍然有效。副本由 ShellExecute 打开，保留原目标、参数、工作目录等属性。移除图标或清空数据时会清理不再使用的副本。

## 升级与卸载

- 使用相同安装位置升级时，安装器会保留 `%LOCALAPPDATA%\EasyDock` 与 `%APPDATA%\EasyDock` 中的用户数据。
- 可在“设置 → 应用 → 已安装的应用”或开始菜单中运行卸载程序。卸载器会删除应用文件、开始菜单快捷方式、卸载注册信息和开机自启项；用户数据默认保留。
- 如要彻底删除用户数据，请先导出配置，再删除 `%LOCALAPPDATA%\EasyDock` 和 `%APPDATA%\EasyDock`。绿色版直接删除解压后的 `EasyDock` 文件夹，并按需删除这两个数据目录。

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

- **窗口层级**：Dock 在后台时为 `HWND_BOTTOM` 且不抢占激活；唤出时置顶并获得前台，失焦后收回。托盘、全局热键和拖放均正常支持。
- **高完整性启动**：若安装器或管理员上下文以 High 完整性启动 EasyDock，应用会通过资源管理器的原生 Medium 主令牌重新启动自身，使资源管理器拖入不受 UIPI 拦截，同时保留命令行参数。
- **高 DPI**：声明 PerMonitorV2；窗口像素按当前显示器 DPI 缩放。显示器变化时重新枚举显示器并自动回退到可用屏幕。
- **单实例**：同一数据目录同时只运行一个 EasyDock 实例。
- **图标加载**：优先读取有效的 256×256 缓存；缓存缺失或源快捷方式改变时重新从 Shell 提取。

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

应用可执行文件与安装程序的产品版本为 `1.0.2-beta`。Windows 的数值文件版本字段按系统要求使用 `1.0.2.0`。

## 源码结构

| 路径 | 内容 |
|---|---|
| `EasyDock/` | 主应用（C#、.NET 10、WinUI 3 / Windows App SDK 2.7.2） |
| `EasyDock.Installer/` | WinUI 3 安装向导 |
| `installer/` | Inno Setup 脚本、WinUI 安装向导构建脚本、绿色版说明 |
| `dist/` | 安装程序、WinUI 安装向导、绿色版与开发用 `app` 联接 |
| `docs/` | 当前版本截图与图标缓存对照图 |

主要实现：`App.xaml.cs` 负责生命周期、单实例与开机自启；`DockWindow.xaml.cs` 负责交互与窗口状态；`IconService.cs` 负责 256×256 图标提取和缓存；`ShortcutStore.cs` 负责快捷方式副本；`SettingsWindow.xaml.cs` 负责设置和配置导入导出；`TrayService.cs` 负责托盘与右 Ctrl Raw Input。

## 许可

本项目采用 GNU General Public License v3.0，详见 [LICENSE](LICENSE)。

界面字体使用随程序分发的 HarmonyOS Sans SC；字体版权与许可条款见 [字体 LICENSE.txt](EasyDock/Assets/Fonts/LICENSE.txt)。
