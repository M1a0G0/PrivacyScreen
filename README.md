# 防窥屏 · PrivacyScreen

[下载源码包](https://github.com/M1a0G0/PrivacyScreen/releases/latest) · [更新记录](CHANGELOG.md) · [贡献指南](CONTRIBUTING.md) · [MIT](LICENSE)

**PrivacyScreen puts a click-through black overlay on active Windows displays.** Extract the source archive and double-click `off.cmd`. Press a local key or click to dismiss. Camera capture is opt-in. The session stays unlocked.

使用 Codex 时，可以让本机显示器显示黑屏，保持 Windows 会话和后台任务运行。借助 Windows 的窗口捕获排除功能，支持该功能的远程桌面或截图工具仍能看到下方的内容。

> [!WARNING]
> 电脑仍处于解锁状态。鼠标和按键可能传给下方的应用，第一次点击也可能触发操作。需要防止他人操作时请使用 **Win ＋ L**。请先在不含敏感信息的桌面上同时验证实体屏幕和远程画面。

## 快速开始

适用于 Windows 10 2004 及以上版本或 Windows 11，x64，需 .NET Framework 4.8 和交互式桌面。基础功能不需要联网、管理员权限、相机或 FFmpeg。

1. 下载并完整解压源码包，保留目录结构。双击根目录的 `off.cmd`。首次启动使用本机 C# 编译器生成 `build\PrivacyScreen.exe`。
2. 按本地键盘按键、点击鼠标、按 `Ctrl＋Alt＋F10` 或再次运行 `off.cmd` 即可解除。移动鼠标不会解除。
3. 更新源码后运行 `.\build.cmd test` 重新编译。删除程序目录即可移除程序，日志和照片需单独管理。

| PowerShell 命令 | 用途 |
| --- | --- |
| `.\off.cmd` | 开启或解除遮罩 |
| `.\build\PrivacyScreen.exe --status` | 一次性显示遮罩窗口覆盖情况，不触发开关 |
| `.\build.cmd test` | 编译并运行离线检查，无需连接相机 |

**Codex Computer Use 与远程兼容性。** 截图、点击和输入能否正常工作取决于实际使用的捕获接口和输入设备。请先用无敏感内容的窗口验证。连接和断开远程会话本身不触发开关。程序按设备名过滤部分虚拟输入，可能误判。远程工具、录屏软件、显示驱动和独占全屏程序的行为可能不同。状态检查只核对窗口位置，无法证明实体显示器的实际画面。切换分辨率时可能短暂露出桌面。

## 本地数据

为兼容 0.1.0，日志目录和相机环境变量仍沿用旧名称。升级后请先退出旧版，重新编译，旧照片不会自动迁移。

- `%LOCALAPPDATA%\DeskVeil\logs\off.log` 每次切换写入北京时间（UTC＋8，精确至毫秒）及“开”或“关”。达到 256 KiB 后轮换为 `off.previous.log`，只保留上一份。强制结束或断电可能缺少关闭记录。
- 不记录键值、鼠标轨迹或屏幕内容，不向项目维护者发送遥测。可选相机模式会访问指定的局域网设备并在项目目录保存照片。若项目目录启用了云同步，照片也可能被同步。

## 可选功能 · C10 云台相机

**默认关闭。** 仅在你有权拍摄且已告知相关人员的环境中使用。先运行 `.\build.cmd`。在可信的隔离网络中连接支持本项目流格式的 C10，另行安装可信的 FFmpeg，随后在 PowerShell 中填写实际参数。下列地址仅供示例。

~~~powershell
$env:DESKVEIL_BIND = '192.0.2.10'
$env:DESKVEIL_CAMERA = '192.0.2.20'
$env:DESKVEIL_FFMPEG = 'C:\Tools\ffmpeg\bin\ffmpeg.exe'
.\build\PrivacyScreen.exe --camera
~~~

第一个地址是本机有线网卡 IPv4，第二个是相机 IPv4。程序不会修改网络配置。仅设置环境变量不会开启拍照。已开启遮罩时，再次运行会解除原会话，是否拍照由第一次启动的参数决定。

开启后持续接收明文 RTSP/TCP（554、`/stream=0`、`trackID=1`、H.265、负载类型 96），在内存中缓存一组压缩画面（上限 4 MiB），不保存录像。正常解除时尝试选取解除后 1 秒内接收的完整帧，再调用 FFmpeg 将画面旋转 180° 并保存一张 JPEG 至项目根目录的 `off-photos` 文件夹（需可写）。文件名中的毫秒差表示接收延迟，无法证明曝光时刻或保证 1 秒内写完文件。超时会提示失败。照片不会自动清理。

## 开发

`src/Veil.cs` 管理窗口、输入及开关日志，`src/OffStatus.cs` 核对显示器覆盖，`src/ExitC10.cs` 处理可选的相机连接。测试位于 `tests/Tests.cs`。详见 [贡献指南](CONTRIBUTING.md) 和 [安全说明](SECURITY.md)。
