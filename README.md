# IconForge // 任意文件自定义图标引擎

> 官方网站：[www.srzxkj.com](https://www.srzxkj.com)

**IconForge** 是一款专为 Windows 打造的任意文件/文件夹图标自定义工具，采用黑曜石赛博科技 HUD 面板设计。无需修改文件后缀、不影响同类型其他文件，且支持免管理员权限注册（`HKCU`）。

## 核心特性

1. **任意文件支持**：通过原生 64 位 Windows Shell COM 图标扩展（`IconForge.ShellExt.comhost.dll`）注册到 `HKCU\Software\Classes\*\ShellEx\IconHandler`，可单独修改任意单个文件图标。
2. **特殊类型全兼容**：
   - **文件夹**：自动使用原生 `desktop.ini` 机制。
   - **快捷方式（`.lnk`）**：自动使用原生 `IShellLink` 修改。
   - **自带 IconHandler 的文件类型**：自动启用代理转发模式（Proxy），仅接管已定制的文件，其余文件无缝回退至原处理程序。
3. **双层持久化**：同时写入 **NTFS 备用数据流（ADS）** 与 `%LOCALAPPDATA%\IconForge\mappings.tsv`，在 NTFS 盘上重命名或同盘移动文件时图标也不会丢失。
4. **高清多尺寸图标转换**：直接拖入 `.ico` / `.png` / `.jpg` / `.webp` / `.bmp`，自动生成包含 `16/32/48/64/128/256px` 的多分辨率 `.ico` 缓存。
5. **内置 8 款赛博科技风预设图标**：开箱即用，支持一键预览与应用。
6. **右键菜单集成**：一键安装 Windows 右键菜单（右键任意文件或文件夹 →「使用 IconForge 自定义图标」）。
7. **另类后缀伪装（Extension Alias）**：可将任意文件改写成自定义另类后缀（如 `.rdp` → `.aat`），保留自定义图标的同时，双击依然按原后缀对应程序无缝打开（兼容 `mstsc.exe`、Office 等严格校验后缀的程序），并支持一键还原原后缀。
8. **Cloudflare Workers + D1 匿名使用统计**：内置免费统计后端与赛博风可视化看板（见 `telemetry-worker/`），客户端仅在打开主界面时异步上报本地随机生成的匿名设备 ID 与版本号，**绝不收集任何文件路径、文件名或个人隐私**，且可在「引擎与集成」面板随时关闭。

## 快速启动

直接运行编译好的程序：
`src\IconForge.App\bin\Release\net10.0-windows\IconForge.exe`

或运行一键编译启动脚本：
```powershell
.\scripts\Build-And-Run.ps1
```

## 安全卸载

在程序左侧切换到 **「引擎与集成」**：
1. 点击 **「移除右键菜单」**
2. 点击 **「安全卸载引擎」**（会自动还原所有代理的注册表项并清理 CLSID）
3. 如需恢复某文件默认图标，可在 **「已定制资产」** 中一键还原。
