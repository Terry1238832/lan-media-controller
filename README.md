# 声屿 · Sound Isle 4.0

在 Windows、macOS、Android 和 iOS 上控制本机或同一局域网内的播放器。没有外部播放器时也能离线听海浪、夜雨或风铃。

[下载 4.0.0](https://github.com/Terry1238832/lan-media-controller/releases/tag/v4.0.0) · [局域网协议](PROTOCOL.md) · [设计与资源](DESIGN.md)

![声屿 Windows 播放界面，示例曲目与设备](docs/windows/coast.png)

<p align="center">
  <img src="docs/screens/android.png" width="32%" alt="Android 播放中">
  <img src="docs/screens/ios.png" width="32%" alt="iPhone 主界面">
</p>

[macOS 窗口截图](docs/screens/macos.png) · [Android 横屏截图](docs/screens/android-landscape.png)

## 从海岸开始

- 点击设备名选择本机或附近设备。找不到对方时可以重新搜索，或在设置中输入另一台设备的 IPv4 地址。只在信任的局域网中使用，当前协议允许同一网络内的设备相互控制。
- 点击曲名上方的音源名，在系统播放器、各个应用和本地声景之间切换。选择声景后点击播放，上一首和下一首可以切换曲目。
- 拖动帆船或时间轴预览，松手后跳转。两侧的 15 秒按钮可以快进或后退。未知时长的直播不支持拖动。
- 右上角可选「落日航线」「极光之夜」「晴空海岸」。切换海景不会自动开始播放。设置中可停止环境动画、调整声景音量。
- 计时器支持 15、30、45、60 分钟后暂停。切换设备或音源会取消定时。双箭头进入沉浸模式。

## 安装

| 平台 | 文件与要求 |
| --- | --- |
| Windows x64 | 直接打开便携 EXE。窗口关闭后程序驻留托盘。 |
| macOS 13+ | 打开通用 DMG，拖到“应用程序”。支持 Apple 芯片和 Intel。应用使用临时签名，未经 Apple 公证。 |
| Android 8+ | 安装签名 APK。3.x 的构建签名会变，出现签名冲突时需要先卸载旧版，会清除该应用的本地设置。控制本机其他应用前，请在声屿设置中开启通知使用权。 |
| iOS 16+ | IPA 为未签名真机包。需自行签名，或用 Xcode 打开 `ios/LanMediaController.xcodeproj` 选择自己的开发团队运行。系统和播放器权限会影响可用的控制能力。 |

局域网同步不使用云中继。请允许本地网络访问，确保防火墙放行 TCP 和 UDP 端口 `53318`。在 Android 和桌面端可以开启自启动，iOS 后台通信和定时执行受系统调度限制。

## Windows 快捷键

| 快捷键 | 操作 |
| --- | --- |
| 空格 | 播放或暂停 |
| ← / → | 跳转 15 秒，进度条聚焦时按 5 秒调整 |
| Ctrl + M | 切换置顶迷你播放器 |
| F11 | 切换沉浸模式 |
| Esc | 退出当前面板或模式 |

关闭窗口后程序留在托盘。再次打开 EXE 可恢复窗口。需要完全退出时，在设置或托盘菜单中选择「退出程序」。

### 构建与验证

在 Windows x64 上安装 .NET 8 SDK 后，从仓库根目录执行以下命令。

```powershell
dotnet run --project tests/WindowsChecks -c Release -r win-x64 -- build/previews --audio
dotnet publish windows/LanMediaController.csproj -c Release -r win-x64 --self-contained true -o dist/windows
```

测试使用模拟设备，`--audio` 额外测试系统静音播放。仓库包含离线风景和图标资源，只有调整生成算法时才需要运行 `dotnet run --project tools/Horizon -c Release`。

### 其他平台与发布

Android 使用 JDK 17、Android SDK 34、Gradle 8.7，执行 `gradle -p android assembleDebug`。未配置发布密钥时，`assembleRelease` 生成未签名 APK。iOS 使用 Xcode，macOS 的通用二进制、资源打包和辅助框架构建命令见 [Actions 工作流](.github/workflows/build-release.yml)。

主分支构建会生成四个平台的候选包。也可以手动运行工作流，勾选 `previews` 生成 macOS 窗口、iPhone 模拟器和 Android 模拟器截图，并检查 Android 旋转屏幕后音频是否仍在播放。发布时在签名主机上检出对应提交，使用 PowerShell 7、GitHub CLI、JDK 和 Android SDK Build Tools 执行以下命令。脚本核对提交、签名证书与文件完整性，输出四个分发包和 SHA-256 校验清单。仅将这五个文件附加到对应提交的 GitHub Release，`inputs` 子目录留在本地。

```powershell
./scripts/prepare-release.ps1 -RunId $runId -BuildTools $buildTools -JavaHome $javaHome
```
