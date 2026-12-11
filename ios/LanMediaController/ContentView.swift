import SwiftUI

@main
struct LanMediaControllerApp: App {
    @StateObject private var engine = MediaRemoteBridge.shared

    var body: some Scene {
        WindowGroup {
            ContentView(engine: engine)
                .onAppear { engine.start() }
                .preferredColorScheme(.dark)
        }
    }
}

struct ContentView: View {
    @ObservedObject var engine: MediaRemoteBridge
    @State private var nameInput = ""
    @State private var showManualIP = false
    @State private var manualIPInput = ""
    @State private var manualIPStatus = "直连"

    private let bgColor = Color(red: 0.043, green: 0.067, blue: 0.125)
    private let cardBg = Color(red: 0.086, green: 0.125, blue: 0.212)
    private let borderColor = Color.white.opacity(0.08)

    var body: some View {
        ZStack {
            bgColor.ignoresSafeArea()
            ScrollView {
                VStack(spacing: 14) {
                    headerBar
                    identityAndScanCard
                    playersSection
                }
                .padding(16)
            }
        }
        .onAppear {
            nameInput = engine.deviceName
        }
    }

    private var headerBar: some View {
        HStack(spacing: 10) {
            ZStack {
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .fill(LinearGradient(colors: [.blue, .purple], startPoint: .topLeading, endPoint: .bottomTrailing))
                    .frame(width: 34, height: 34)
                Image(systemName: "waveform.circle.fill")
                    .font(.system(size: 18, weight: .semibold))
                    .foregroundColor(.white)
            }

            VStack(alignment: .leading, spacing: 2) {
                Text("四端局域网媒体控制器")
                    .font(.system(size: 16, weight: .bold))
                    .foregroundColor(.white)
                Text("LocalSend 极简直连 · 发现即控制")
                    .font(.system(size: 11))
                    .foregroundColor(.white.opacity(0.55))
            }

            Spacer()

            HStack(spacing: 5) {
                Circle().fill(Color.green).frame(width: 7, height: 7)
                Text(engine.displayedLanName)
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(.white)
                    .lineLimit(1)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(cardBg)
            .overlay(Capsule().stroke(borderColor, lineWidth: 1))
            .clipShape(Capsule())
        }
    }

    private var identityAndScanCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("本机名称")
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(.white.opacity(0.6))
                IOSPlatformBadge(platform: .ios)
                Spacer()
                Text("后台保活已开启")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundColor(.green)
            }

            HStack(spacing: 8) {
                TextField("输入设备名称", text: $nameInput)
                    .font(.system(size: 14))
                    .foregroundColor(.white)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 10)
                    .background(Color.black.opacity(0.32))
                    .cornerRadius(10)
                    .overlay(RoundedRectangle(cornerRadius: 10).stroke(borderColor, lineWidth: 1))

                Button(action: { engine.saveDeviceName(nameInput) }) {
                    Text("保存名称")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(.white)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 10)
                        .background(Color.white.opacity(0.12))
                        .cornerRadius(10)
                }
            }

            Divider().background(borderColor)

            HStack(spacing: 8) {
                Button(action: { engine.scanNearbyDevices() }) {
                    HStack(spacing: 6) {
                        Image(systemName: "arrow.triangle.2.circlepath")
                        Text(engine.isScanning ? "正在扫描局域网设备..." : "扫描附近设备")
                    }
                    .font(.system(size: 13, weight: .bold))
                    .foregroundColor(.white)
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, 10)
                    .background(engine.isScanning ? Color.blue.opacity(0.65) : Color.blue)
                    .cornerRadius(10)
                }

                Button(action: { showManualIP.toggle() }) {
                    Text("+ 手动 IP")
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundColor(.white)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 10)
                        .background(Color.white.opacity(0.1))
                        .cornerRadius(10)
                }
            }

            if showManualIP {
                HStack(spacing: 8) {
                    TextField("输入局域网 IP（如 10.0.0.206）", text: $manualIPInput)
                        .keyboardType(.numbersAndPunctuation)
                        .font(.system(size: 13, design: .monospaced))
                        .foregroundColor(.white)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 9)
                        .background(Color.black.opacity(0.32))
                        .cornerRadius(10)
                        .overlay(RoundedRectangle(cornerRadius: 10).stroke(borderColor, lineWidth: 1))

                    Button(action: {
                        manualIPStatus = "连接中..."
                        let target = manualIPInput
                        Task {
                            let ok = await engine.connectManualIP(target)
                            manualIPStatus = ok ? "已连接" : "未响应"
                            if ok { manualIPInput = "" }
                            try? await Task.sleep(nanoseconds: 1_200_000_000)
                            manualIPStatus = "直连"
                        }
                    }) {
                        Text(manualIPStatus)
                            .font(.system(size: 13, weight: .semibold))
                            .foregroundColor(.white)
                            .padding(.horizontal, 14)
                            .padding(.vertical, 9)
                            .background(Color(red: 0.06, green: 0.72, blue: 0.5))
                            .cornerRadius(10)
                    }
                }
            }
        }
        .padding(16)
        .background(cardBg)
        .cornerRadius(16)
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(borderColor, lineWidth: 1))
    }

    private var playersSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("附近设备播放器（发现即控制）")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundColor(.white.opacity(0.65))
                Spacer()
                Text(engine.nearbyPeers.isEmpty ? "本机 + 0 台附近设备" : "已发现 \(engine.nearbyPeers.count) 台附近设备")
                    .font(.system(size: 12))
                    .foregroundColor(.white.opacity(0.5))
            }
            .padding(.horizontal, 4)

            IOSPlayerCardView(
                deviceName: engine.deviceName,
                platform: .ios,
                subTag: "本机",
                player: engine.localPlayer,
                nowMs: engine.uiTick
            ) { action, pos in
                engine.sendCommand(to: engine.deviceId, action: action, position: pos)
            }

            ForEach(engine.nearbyPeers) { peer in
                IOSPlayerCardView(
                    deviceName: peer.alias,
                    platform: peer.platform,
                    subTag: peer.ip.isEmpty ? "局域网" : peer.ip,
                    player: peer.player,
                    nowMs: engine.uiTick
                ) { action, pos in
                    engine.sendCommand(to: peer.id, action: action, position: pos)
                }
            }
        }
    }
}

struct IOSPlatformBadge: View {
    let platform: IOSPlatformType

    var body: some View {
        Text(platform.displayName)
            .font(.system(size: 11, weight: .bold))
            .foregroundColor(fgColor)
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(fgColor.opacity(0.18))
            .cornerRadius(7)
    }

    private var fgColor: Color {
        switch platform {
        case .windows: return Color(red: 0.38, green: 0.65, blue: 0.98)
        case .macos: return Color(red: 0.75, green: 0.52, blue: 0.99)
        case .ios: return Color(red: 0.96, green: 0.45, blue: 0.71)
        case .android: return Color(red: 0.20, green: 0.83, blue: 0.60)
        }
    }
}

struct IOSPlayerCardView: View {
    let deviceName: String
    let platform: IOSPlatformType
    let subTag: String
    let player: IOSPlayerState
    let nowMs: Int64
    let onCommand: (String, Double) -> Void

    @State private var isDragging = false
    @State private var dragValue: Double = 0

    private let cardBg = Color(red: 0.086, green: 0.125, blue: 0.212)

    var body: some View {
        let maxDur = max(1.0, player.duration > 0 ? player.duration : 300.0)
        let displayedPos = isDragging ? dragValue : min(maxDur, player.livePosition(nowMs: nowMs))
        let isSelf = subTag == "本机"

        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 8) {
                IOSPlatformBadge(platform: platform)
                Text(deviceName)
                    .font(.system(size: 15, weight: .bold))
                    .foregroundColor(.white)
                    .lineLimit(1)

                Text(subTag)
                    .font(.system(size: 10, weight: .semibold, design: .monospaced))
                    .foregroundColor(isSelf ? .white.opacity(0.6) : .green)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 3)
                    .background(isSelf ? Color.white.opacity(0.08) : Color.green.opacity(0.16))
                    .cornerRadius(6)

                Spacer()

                if !player.appName.isEmpty {
                    Text(player.appName)
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundColor(Color(red: 0.98, green: 0.75, blue: 0.14))
                        .padding(.horizontal, 7)
                        .padding(.vertical, 3)
                        .background(Color.yellow.opacity(0.14))
                        .cornerRadius(6)
                        .lineLimit(1)
                }
            }

            HStack(spacing: 6) {
                Circle()
                    .fill(player.isPlaying ? Color.green : Color.gray.opacity(0.5))
                    .frame(width: 8, height: 8)
                Text(player.displayTrackLine)
                    .font(.system(size: 13, weight: .medium))
                    .foregroundColor(player.hasMedia ? .white.opacity(0.9) : .white.opacity(0.45))
                    .lineLimit(1)
            }

            // Control 1: Progress Bar (seek + play on release)
            VStack(spacing: 4) {
                Slider(
                    value: Binding(
                        get: { displayedPos },
                        set: { dragValue = $0; isDragging = true }
                    ),
                    in: 0...maxDur,
                    onEditingChanged: { editing in
                        isDragging = editing
                        if !editing { onCommand("seek", dragValue) }
                    }
                )
                .tint(player.isPlaying ? Color(red: 0.06, green: 0.72, blue: 0.5) : .blue)

                HStack {
                    Text(iosFormatSeconds(displayedPos))
                    Spacer()
                    Text(player.duration > 0 ? iosFormatSeconds(player.duration) : "--:--")
                }
                .font(.system(size: 11, design: .monospaced))
                .foregroundColor(.white.opacity(0.55))
            }

            // Controls 2, 3, 4: Previous, Play/Pause, Next (ONLY these 4 controls)
            HStack(spacing: 10) {
                Button(action: { onCommand("prev", 0) }) {
                    Label("上一章", systemImage: "backward.end.fill")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(.white)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 10)
                        .background(Color.white.opacity(0.09))
                        .cornerRadius(10)
                }

                Button(action: { onCommand("toggle", 0) }) {
                    Label(player.isPlaying ? "暂停" : "播放", systemImage: player.isPlaying ? "pause.fill" : "play.fill")
                        .font(.system(size: 14, weight: .bold))
                        .foregroundColor(.white)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 10)
                        .background(player.isPlaying ? Color(red: 0.06, green: 0.72, blue: 0.5) : .blue)
                        .cornerRadius(10)
                }

                Button(action: { onCommand("next", 0) }) {
                    Label("下一章", systemImage: "forward.end.fill")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(.white)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 10)
                        .background(Color.white.opacity(0.09))
                        .cornerRadius(10)
                }
            }
        }
        .padding(16)
        .background(cardBg)
        .cornerRadius(16)
        .overlay(
            RoundedRectangle(cornerRadius: 16)
                .stroke(player.isPlaying ? Color.green.opacity(0.55) : Color.white.opacity(0.08), lineWidth: 1.2)
        )
    }
}
