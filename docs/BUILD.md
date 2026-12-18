# 构建和运行 DesktopKit

[返回功能介绍](../README.md)

## 从源码构建

在 Windows 11 x64 上安装 .NET 10 SDK 和 Zig，将 `dotnet` 和 `zig.exe` 放到 PATH。已验证 SDK 10.0.201 和 Zig 0.13.0。首次还原 NuGet 依赖需要网络或完整的本地包缓存。仅运行程序的电脑需要 x64 .NET 10 桌面运行时。

在仓库根目录打开 PowerShell，依次执行以下命令。某一步失败时，请先解决报错再继续。

```powershell
.\native\build.ps1 -Zig zig.exe -OutDir "$PWD\native-build"
dotnet run --project .\tests\Checks.csproj -c Release
dotnet restore .\fans\DesktopKit.Fans.csproj --locked-mode
dotnet publish .\fans\DesktopKit.Fans.csproj -c Release --no-restore -o .\publish
dotnet publish .\src\DesktopKit.csproj -c Release -o .\publish
Copy-Item -LiteralPath .\native-build\DesktopKit.Xaml.dll -Destination .\publish
```

首次构建完成后运行 `.\publish\DesktopKit.exe`。主程序使用普通权限，默认关闭登录启动和所有模块。再次打开程序会唤起现有窗口。

**构建顺序很重要。** 原生构建脚本会把配套 DLL 的 SHA-256 写进 `src/Taskbar/ComponentHash.cs`，主程序据此核对组件。再次构建时给 `-OutDir` 选择一个新的目录，并同步修改最后一行的复制来源。请将同一次构建的 `DesktopKit.exe`、`DesktopKit.Fans.exe` 和 `DesktopKit.Xaml.dll` 放在一起，保留各项目所需的依赖文件。无需将构建期间变化的本地哈希单独提交。

## 兼容性与权限

| 模块 | 运行条件与限制 |
| --- | --- |
| F1 截图 | 普通权限。用 GDI 冻结画面，每块显示器有独立遮罩，选区按虚拟桌面物理像素计算。实测为单屏 SDR。混合缩放多屏与 HDR 色彩尚待实测 |
| 透明任务栏 | 当前仅在单屏 Windows 11 XAML 任务栏启用。测试系统版本为 26300.10251。请先退出其他任务栏美化工具。未匹配目标、组件不配套或系统阻止加载时，查看模块状态并停用该项 |
| 风扇监测 | 显卡通过 NVML 读取第一张 NVIDIA 设备，具体读数取决于驱动支持。主板和 CPU 使用 LibreHardwareMonitorLib 0.9.6。测试环境安装了 PawnIO，读取主板需要管理员权限。仓库不含驱动 |
| 机箱调速 | 当前只适配测试过的 ASUS PRIME B660M-K D4 与 NCT6798D 组合，并要求独立的本机接线记录。显卡、CPU 散热器及无法确认用途的接口保持只读 |

### 透明组件的生命周期

模块通过 XAML Diagnostics 加载自研的 `DesktopKit.Xaml.dll`，只处理任务栏背景和顶部分隔线。正常停用时恢复原样式。组件可能在资源管理器内休眠，下次启用会复用。更新这份 DLL 之前先停用透明并退出工具箱，等旧组件在下次登录时释放，避免覆盖仍在使用的文件。

### 风扇调速的范围

测试机的 CPU 接口是经实机辨认的 #2，#1 按排除法指定为机箱接口。其他机器即使主板型号相同，接线也可能不同。当前没有通用接线向导。仓库不分发接线记录，也不会根据设备名自动生成记录。缺少已验证的本机对应关系时，只使用监测和预览。

曲线使用 CPU 封装与 GPU 核心温度中的较高值。调速期间发现传感器不可用、CPU 风扇反馈无效、机箱风扇持续停转、控制反馈持续异常或 Fan Control 进程运行时，程序会中止调速并尝试交还主板。强制结束进程以及硬件或驱动故障可能妨碍恢复。当前仅完成低温段实测，尚未验证长时间高负载运行。

### 可选的风扇自动恢复任务

只查看界面、使用截图或设置任务栏时请跳过本节。安装任务不会授予调速许可，也无法替代接线核对。

1. 确认已审阅要运行的风扇程序和安装脚本，将程序放在最终使用的目录。更新前从托盘正常退出工具箱，等待风扇进程退出。
2. 使用同一账户的 64 位管理员 PowerShell 在仓库根目录执行以下命令。如已移动程序，把第一行改成最终目录。

```powershell
$install = (Resolve-Path -LiteralPath .\publish).Path
$hash = (Get-FileHash -LiteralPath "$install\DesktopKit.Fans.exe" -Algorithm SHA256).Hash
.\setup\Install-FanTask.ps1 -InstallFrom $install -ExpectedSha256 $hash
```

3. 正常启动主程序。首次明确确认后，风扇程序会记住本机的接口和曲线。之后由主框架按需启动任务，需通过连续三次采样检查才会调速。单独保存预设不授予调速许可。

任务仅在当前用户会话中按需运行，没有独立登录触发器。任务使用 Program Files 下的受保护副本。更新风扇程序或更换主程序路径时，需要重新执行安装脚本。只替换主程序旁的风扇文件无法更新受保护副本。

## 配置和自启

- 用户设置和运行日志位于 `%LOCALAPPDATA%\DesktopKit`。开关、截图目录、曲线和接线记录均留在本机。受保护的自动恢复许可单独保存。
- 「登录时启动」在当前用户的 Run 启动项中登记 `DesktopKit.exe --login`。登录到热键就绪可能存在延迟。运行记录可用于核对实际延迟。
- 正常退出会释放 F1 并尝试还原任务栏和风扇。要持续关闭自动调速，请先在风扇页选择「恢复主板控制」。

## 代码入口

| 目录 | 内容 |
| --- | --- |
| [src](../src) | 托盘、单实例、卡片主页、设置和模块生命周期。新模块实现 `IModule`，在 `Catalog.BuiltIn` 登记并添加主页入口 |
| [src/Capture](../src/Capture) | 屏幕冻结、遮罩、选区、复制和 PNG 保存 |
| [src/Taskbar](../src/Taskbar) 与 [native](../native) | 任务栏状态、系统通知和 C++ 组件 |
| [fans](../fans) 与 [setup](../setup) | 独立风扇进程、传感器、曲线、接线检查与安装脚本 |
| [tests](../tests) | 临时配置、坐标计算、启动和模块检查、模拟风扇设备及故障恢复测试 |

v0.6.0 的 94 项自动检查已通过。测试使用模拟风扇设备，不改动实际转速。任务栏效果、实体按键和风扇实机读数仍需在目标环境验证。
