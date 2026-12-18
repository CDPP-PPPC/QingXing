# 轻行续航 · QingXing

Windows 笔记本省电工具。为文档、课件、网页等日常任务提供可调节的电源策略，并根据本机电池放电情况估算续航。

**0.1.0 预览版** · Windows 10 / 11 x64 目标平台 · MIT License

## 功能

- 0–6 档 CPU 设置和手动上限，交流与电池供电均适用。自动升档可选择 4–6 小时目标，达到采样条件后根据电池功耗判断是否继续升档。
- 在独立副本中修改 Windows 处理器、PCIe、无线网卡的省电参数，并尽量请求 Windows 最佳能效模式。可恢复原电源计划。
- 单内屏可选择支持的 60 Hz 模式，并回读实际显示信号。亮度由用户手动调节。
- 显示电池容量、放电功耗、近期均值、续航估算和主屏输出显卡。进程诊断用五秒 CPU 时间差定位活跃后台。
- 可选退出 Wallpaper Engine 的当前进程，并暂时停止其运行服务。恢复时重新启动原先运行的服务，服务启动类型及登录启动项保留原设置。
- Lenovo Legion 83DF 机型提供安静模式和显卡状态回读。当且仅当检测到该机型与 Core i9-14900HX 时使用专用大小核策略。其他设备使用 Windows 通用策略。

## 使用

1. 运行 `QingXing.exe`，系统将请求管理员权限以便创建独立电源计划。
2. 根据办公需求选择档位。一般可从 3 档开始，确认可选设置后点击“启用 / 重新应用”。档位越高，CPU 限制越严格，性能下降可能更明显。
3. 拔电后查看近期功耗。连接电源时，电脑的实际交流耗电需要外接功率计测量。
4. 对于双显卡笔记本，可使用厂商提供的显卡切换工具选择核显模式。应用显示主屏输出显卡，受支持的联想机型还会显示独显退出的确认状态。GPU 模式及重启由厂商工具和用户操作。
5. 完成使用后点击“恢复原设置”或关闭程序。若异常退出，重新打开软件即可按保存的恢复记录重试。

每台电脑的电池满充容量和固件支持不同。四小时目标按保留 10% 电量计算，目标平均功耗等于满充 Wh × 0.9 ÷ 4。十五分钟容量差或短期读数只能估算续航，完整使用四小时才能验证实际效果。

## 兼容性

| 平台 | 状态 |
|---|---|
| Lenovo Legion 83DF + i9-14900HX / Windows 11 | 已通过实机硬件读取、各档交流及电池设置回读、三档启用与原计划恢复测试。新版放电功耗尚待对照验证 |
| 其他 Windows 10 / 11 x64 Intel、AMD 电脑 | 通用电源策略已实现，需要更多实机测试 |
| ARM64、macOS、Linux | 暂未支持 |

硬件和 Windows 可能忽略某些可写策略。软件回读配置值，并将不适用的可选项标记为跳过。双显卡模式、驱动与 USB 物理供电因机型而异，因此仅针对已验证的联想接口提供专用功能。USB 设备保持连接，普通工作应用和网络连接不由程序关闭。

## 构建与测试

Windows x64，使用内置 .NET Framework 4.x 编译器和 PowerShell。无第三方运行时包依赖，IDE 项目面向 .NET Framework 4.8。

```powershell
.\build.ps1
.\build\Check.exe
.\build\Check.exe --probe
```

`--probe` 读取硬件和活动计划。管理员环境可运行 `Check.exe --test-plan` 检查一个未激活的临时计划及其 AC/DC 回读，测试会清理该计划。`Check.exe --test-active` 会短暂启用三档测试计划，并立即恢复原电源计划。GitHub Actions 配置会构建并运行离线逻辑测试。

## 数据与反馈

日志、放电记录和恢复文件保存在 `%LOCALAPPDATA%\QingXing`。程序无上传接口。提交问题时可提供硬件型号、Windows 版本、场景、档位、显示和 GPU 状态，以及同条件下 A/B 平均功耗。日志可能包含本机配置或应用名称，分享前请筛选。

建议在同一亮度、网络、刷新率和任务下比较，每组至少 15 分钟，记录容量差及平均放电功耗。

## 参考

- [Windows Processor power management](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configure-processor-power-management-options)
- [Windows SYSTEM_BATTERY_STATE](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-system_battery_state)
- [Windows QueryDisplayConfig](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig)
- [Lenovo 纯集显模式](https://iknow.lenovo.com.cn/app/detail/430015)
