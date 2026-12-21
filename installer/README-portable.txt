EasyDock Alpha 1.0.0 绿色版（win-x64）
=====================================

双击 EasyDock.Alpha.exe 即可运行，无需安装，也不需要管理员权限。
请保持整个文件夹完整，不能只复制 exe。

常用操作
--------
- 双击右 Ctrl：唤出 Dock（约 500ms 内连续轻按两次右侧 Ctrl）
- 单击托盘图标：唤出 Dock；右键托盘图标：打开设置
- 设置页最上方：开机自启开关
- 设置页“配置文件与数据”：导出/导入 config.json、清空全部数据

数据位置（按原设计放在 AppData，不写入解压目录）
------------------------------------------------
- 运行状态：%LOCALAPPDATA%\EasyDockAlpha\state.json
- 完整配置：%APPDATA%\EasyDockAlpha\config.json
- 日志：%LOCALAPPDATA%\EasyDockAlpha\easydock-alpha.log

绿色版不会创建卸载项或快捷方式。若要卸载，直接删除整个文件夹，
再按需删除上面两个 AppData 数据目录即可（删数据前可先在设置页导出配置）。
