# 四端局域网媒体控制器 LanMediaController

## Windows 3.5.0 · 黑胶聆听室

- 从左侧选择播放设备，窄窗口可从顶部切换。设备有多个播放器时，点击右上角的应用名选择音源。播放、暂停和进度控制仅作用于当前选择。
- 播放已知时长的内容时，可以拖动进度、用方向键调整 5 秒，或点击前后跳转 15 秒。时长未知时只显示已播放时间。
- 在「手动连接」输入另一台设备的 IPv4 地址。左下角显示连接类型和本机地址。Windows 客户端不再查询 Wi-Fi 名称，也不再转发其他设备的网络名称，无需为此关闭系统定位。
- 点击窗口关闭按钮后，程序会留在托盘，重新打开程序会唤回窗口。完全关闭请右键托盘图标，选择「退出程序」。开机启动可在设置中调整。

在 Windows x64 上安装 .NET 8 SDK 后，从仓库根目录执行以下命令。第一条运行离线界面与播放器检查，第二条生成独立运行的便携版。

```powershell
dotnet run --project tests/WindowsChecks -c Release -r win-x64
dotnet publish windows/LanMediaController.csproj -c Release -r win-x64 --self-contained true -o dist/windows
```

## 跨平台发现与同步

采用与 **LocalSend** 相同的**纯局域网发现 + 发现即控制**逻辑（无房间、无匹配码、无外部云中继），并支持各平台**原生开机自启**：

- **LocalSend 式极简体验**：同一 Wi-Fi / 局域网下的 Windows、macOS、iOS、Android 设备打开即自动互相发现，自动列出附近设备，无需建房/加房/退房；支持一键「🔄 扫描附近设备」与「+ 手动 IP」直连。
- **纯局域网三通道发现（端口 `53318`）**：UDP 组播 (`224.0.0.167:53318`) + 子网广播 + 并发 `/24` 网段 HTTP 扫描（1.2 秒扫完整个局域网，绕过路由器拦截广播与单向防火墙）。
- **原生开机自启**：
  - **Windows**：写入当前用户注册表 `Run` 键（免管理员权限），开机静默驻留系统托盘；
  - **macOS**：写入 `~/Library/LaunchAgents` 登录项，开机静默驻留顶部菜单栏；
  - **Android**：集成 `BOOT_COMPLETED` 开机广播接收器，开机自动拉起后台同步服务；
  - **iOS**：内置 `UIBackgroundModes = audio` 后台保活，切到喜马拉雅或锁屏持续在线。
- **极简 4 项媒体控制**：拖动进度条并开始播放、`⏮ 上一章`、`▶ 播放 / ⏸ 暂停`、`⏭ 下一章`。

详见 [PROTOCOL.md](PROTOCOL.md)。
