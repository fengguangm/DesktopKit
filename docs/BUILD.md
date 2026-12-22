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
dotnet publish .\helper\DesktopKit.F1.csproj -c Release -o .\publish
New-Item -ItemType Directory -Force -Path .\publish\setup | Out-Null
Copy-Item -LiteralPath .\setup\Install-F1Task.ps1 -Destination .\publish\setup
Copy-Item -LiteralPath .\native-build\DesktopKit.Xaml.dll -Destination .\publish
```

首次构建完成后运行 `.\publish\DesktopKit.exe`。主程序使用普通权限，默认关闭登录启动和所有模块。再次打开程序会唤起现有窗口。

**构建顺序很重要。** 原生构建脚本会把配套 DLL 的 SHA-256 写进 `src/Taskbar/ComponentHash.cs`，主程序据此核对组件。再次构建时给 `-OutDir` 选择一个新的目录，并同步修改最后一行的复制来源。请将同一次构建的 `DesktopKit.exe`、`DesktopKit.Fans.exe` 和 `DesktopKit.Xaml.dll` 放在一起，保留各项目所需的依赖文件。无需将构建期间变化的本地哈希单独提交。

## 兼容性与权限

| 模块 | 运行条件与限制 |
| --- | --- |
| F1 截图 | 主程序使用普通权限。管理员窗口可选装 F1 助手。用 GDI 冻结画面，每块显示器有独立遮罩，选区按虚拟桌面物理像素计算。实测为单屏 SDR。混合缩放多屏与 HDR 色彩尚待实测 |
| 透明任务栏 | 当前仅在单屏 Windows 11 XAML 任务栏启用。测试系统版本为 26300.10251。请先退出其他任务栏美化工具。未匹配目标、组件不配套或系统阻止加载时，查看模块状态并停用该项 |
| 风扇监测 | 显卡通过 NVML 读取第一张 NVIDIA 设备，具体读数取决于驱动支持。主板和 CPU 使用 LibreHardwareMonitorLib 0.9.6。测试环境安装了 PawnIO，读取主板需要管理员权限。仓库不含驱动 |
| 主板风扇调速 | 仅在同一 Super I/O 芯片上匹配唯一的测速与控制通道，要求有效温度、转速和控制反馈。无需手工创建接线文件。显卡、泵类标记和用途冲突的通道只读 |

### 可选的 F1 助手

普通窗口能正常截图时无需安装。若管理员权限的程序在前台时按 F1 没有反应，可以安装随包提供的助手。该功能不适用于 Windows 登录、锁屏和系统安全桌面。独占全屏尚未验证。

1. 发行包用户先核对 ZIP 的 SHA-256，完整解压到固定目录。源码构建用户使用上面的 `publish` 目录。若工具箱正在运行，先从托盘正常退出。
2. 审阅 [安装脚本](../setup/Install-F1Task.ps1)，使用同一账户的 64 位管理员 PowerShell，进入 **DesktopKit.exe 所在目录**，执行以下命令。

```powershell
$install = (Get-Location).Path
$hash = (Get-FileHash -LiteralPath .\DesktopKit.F1.exe -Algorithm SHA256).Hash
.\setup\Install-F1Task.ps1 -InstallFrom $install -ExpectedSha256 $hash
```

3. 关闭管理员终端，从资源管理器正常打开 `DesktopKit.exe`，启用「F1 截图」。在运行记录里确认「F1 助手就绪」。切换到目标程序后按 F1，拖动框选，按 Esc 退出。

助手只检测 F1 和修饰键状态，向同一会话中路径匹配的主程序发送截图请求。冻结、框选、剪贴板和保存均由主程序处理。助手不记录输入内容，也不接触截图。热键冲突时助手不会启动，仍可使用托盘截图。

安装脚本在 Program Files 下部署受保护的助手副本，登记以管理员权限按需运行的 `DesktopKit.F1.<用户 SID>` 任务。它没有登录触发器和托盘图标。关闭截图或退出主程序时，助手随之退出。移动主程序或更新助手后需重新执行安装步骤。若只保留普通截图，可先退出工具箱，在任务计划程序中禁用对应的 F1 任务，再重新打开工具箱。

### 透明组件的生命周期

模块通过 XAML Diagnostics 加载自研的 `DesktopKit.Xaml.dll`，只处理任务栏背景和顶部分隔线。正常停用时恢复原样式。组件可能在资源管理器内休眠，下次启用会复用。更新这份 DLL 之前先停用透明并退出工具箱，等旧组件在下次登录时释放，避免覆盖仍在使用的文件。

### 风扇调速的范围

每个有明确 CPU 或机箱用途的风扇接口单独成组。只有通用风扇编号的接口共用一个联动组。两种类型可混用。调速百分比相同并不意味着 RPM 相同。若多把风扇共用同一条主板输出，程序只能给该输出一个目标。

识别依赖硬件库提供的名称和索引，无法检查实际接线。标明 Pump、AIO、Flow 等用途的通道不会加入调速。若可能有水泵或特殊设备接到了普通编号接口，请在启用前将联动组切换为「主板自动」。确认框会列出涉及的各组与目标值。请勿与其他风扇控制软件同时接管。

CPU 风扇使用 CPU 温度。机箱和联动组使用 CPU 与显卡的较高温度，启动时没有识别到支持的 NVIDIA 显卡则只使用 CPU 温度。五点曲线的控制范围为 40% 到 100%，最迟在 80 °C 达到 100%。这些是软件限制，不能保证适合所有硬件。

启用时会记录本次调节的通道、角色和温度源。遇到新增参与通道、接口消失、关键读数丢失、停转、控制反馈持续异常、写入失败或检测到 Fan Control，程序会停止调速并尝试逐路恢复主板控制。恢复失败的通道仍会重试。强制结束进程或驱动故障可能妨碍恢复。

### 可选的风扇自动恢复任务

不需要自动恢复时无需安装此任务。未安装任务时，主框架会在打开风扇页时申请读取主板所需的管理员权限。确认启用仅适用于本次会话。

1. 确认已审阅要运行的风扇程序和安装脚本，将程序放在最终使用的目录。更新前从托盘正常退出工具箱，等待风扇进程退出。
2. 使用同一账户的 64 位管理员 PowerShell 在仓库根目录执行以下命令。如已移动程序，把第一行改成最终目录。

```powershell
$install = (Resolve-Path -LiteralPath .\publish).Path
$hash = (Get-FileHash -LiteralPath "$install\DesktopKit.Fans.exe" -Algorithm SHA256).Hash
.\setup\Install-FanTask.ps1 -InstallFrom $install -ExpectedSha256 $hash
```

3. 正常启动主程序。首次明确确认后，风扇程序会记住本机的接口和曲线。之后由主框架按需启动任务，需通过连续三次采样检查才会调速。单独保存预设不授予调速许可。

任务仅在当前用户会话中按需运行，没有独立登录触发器。任务使用 Program Files 下的受保护副本。更新风扇程序或更换主程序路径时，需要重新执行安装脚本。只替换主程序旁的风扇文件无法更新受保护副本。

从 v0.6.0 升级时，请按本节更新受保护的风扇程序。旧版单路授权不会自动扩展到其他接口。新版使用独立的 `fan-profiles.json` 和 `fan-groups-approval.json`，首次启用请重新核对并确认。

## 配置和自启

- 用户设置和运行日志位于 `%LOCALAPPDATA%\DesktopKit`。分组预设保存在本机。受保护的自动恢复许可单独保存，并核对设备、接口成员、角色、温度源及曲线。
- 「登录时启动」在当前用户的 Run 启动项中登记 `DesktopKit.exe --login`。登录到热键就绪可能存在延迟。运行记录可用于核对实际延迟。
- 正常退出会释放 F1 并尝试还原任务栏和风扇。要持续关闭自动调速，请先在风扇页选择「恢复主板控制」。

## 代码入口

| 目录 | 内容 |
| --- | --- |
| [src](../src) | 托盘、单实例、卡片主页、设置和模块生命周期。新模块实现 `IModule`，在 `Catalog.BuiltIn` 登记并添加主页入口 |
| [src/Capture](../src/Capture) | 屏幕冻结、遮罩、选区、复制和 PNG 保存 |
| [helper](../helper) 与 [Install-F1Task.ps1](../setup/Install-F1Task.ps1) | 管理员窗口的 F1 助手和可选安装脚本 |
| [src/Taskbar](../src/Taskbar) 与 [native](../native) | 任务栏状态、系统通知和 C++ 组件 |
| [fans](../fans) 与 [setup](../setup) | 独立风扇进程、传感器、曲线、分组识别与安装脚本 |
| [tests](../tests) | 临时配置、坐标计算、启动和模块检查、模拟风扇设备及故障恢复测试 |

v0.7.1 的 122 项自动检查已通过，新增 F1 长按去重、组合键过滤和助手会话隔离等检查。分组识别、曲线、逐路写入、异常恢复和授权校验在模拟设备上验证。未在真实主板上进行多路控制或长期负载测试。
