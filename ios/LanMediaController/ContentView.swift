import SwiftUI

// MARK: - Dinggao Optical Light Tokens (iOS)
private enum IOSOpticalTheme {
    static let stageBg = Color(red: 0.969, green: 0.976, blue: 0.988)        // #F7F9FC
    static let cardBg = Color.white                                        // #FFFFFF
    static let recessedBg = Color(red: 0.953, green: 0.965, blue: 0.980)   // #F3F6FA
    static let hairline = Color(red: 0.902, green: 0.925, blue: 0.957)     // #E6ECF4
    static let activeHairline = Color(red: 0.580, green: 0.784, blue: 1.0) // #94C8FF

    static let inkPrimary = Color(red: 0.067, green: 0.078, blue: 0.094)   // #111418
    static let inkSecondary = Color(red: 0.361, green: 0.404, blue: 0.463) // #5C6776
    static let inkMuted = Color(red: 0.580, green: 0.627, blue: 0.690)     // #94A0B0

    static let cobalt = Color(red: 0.086, green: 0.467, blue: 1.0)         // #1677FF
    static let cobaltLight = Color(red: 0.231, green: 0.627, blue: 1.0)    // #3BA0FF
    static let cobaltDeep = Color(red: 0.055, green: 0.369, blue: 0.902)   // #0E5EE6
    static let iceWash = Color(red: 0.933, green: 0.965, blue: 1.0)        // #EEF6FF
    static let iceBorder = Color(red: 0.831, green: 0.910, blue: 1.0)      // #D4E8FF
    static let iceInk = Color(red: 0.071, green: 0.380, blue: 0.851)       // #1261D9

    static var cobaltGradient: LinearGradient {
        LinearGradient(
            colors: [cobaltLight, cobaltDeep],
            startPoint: .topLeading,
            endPoint: .bottomTrailing
        )
    }
}

@main
struct LanMediaControllerApp: App {
    @StateObject private var engine = MediaRemoteBridge.shared

    var body: some Scene {
        WindowGroup {
            ContentView(engine: engine)
                .onAppear { engine.start() }
                .preferredColorScheme(.light)
        }
    }
}

struct ContentView: View {
    @ObservedObject var engine: MediaRemoteBridge
    @State private var nameInput = ""
    @State private var showManualIP = false
    @State private var manualIPInput = ""
    @State private var manualIPStatus = "直连"

    var body: some View {
        ZStack {
            IOSOpticalTheme.stageBg.ignoresSafeArea()
            ScrollView {
                VStack(spacing: 16) {
                    headerBar
                    identityAndScanCard
                    playersSection
                }
                .padding(.horizontal, 18)
                .padding(.vertical, 16)
            }
        }
        .preferredColorScheme(.light)
        .onAppear {
            nameInput = engine.deviceName
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            ZStack {
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(Color.white)
                    .frame(width: 38, height: 38)
                    .overlay(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .stroke(IOSOpticalTheme.hairline, lineWidth: 1)
                    )
                    .shadow(color: Color.black.opacity(0.05), radius: 6, y: 2)

                Circle()
                    .stroke(Color(red: 0.863, green: 0.898, blue: 0.945), lineWidth: 1)
                    .frame(width: 26, height: 26)

                Circle()
                    .fill(IOSOpticalTheme.cobaltGradient)
                    .frame(width: 17, height: 17)
                    .shadow(color: IOSOpticalTheme.cobalt.opacity(0.32), radius: 5, y: 2)

                Image(systemName: "play.fill")
                    .font(.system(size: 7, weight: .bold))
                    .foregroundColor(.white)
                    .offset(x: 0.8)
            }

            VStack(alignment: .leading, spacing: 2) {
                Text("局域网媒体控制")
                    .font(.system(size: 17, weight: .bold))
                    .foregroundColor(IOSOpticalTheme.inkPrimary)
                Text("LAN MEDIA · 发现即控 · 零配对")
                    .font(.system(size: 10.5, weight: .medium))
                    .foregroundColor(IOSOpticalTheme.inkMuted)
            }

            Spacer()

            HStack(spacing: 5) {
                Circle()
                    .fill(IOSOpticalTheme.cobalt)
                    .frame(width: 7, height: 7)
                Text(engine.displayedLanName)
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundColor(IOSOpticalTheme.inkPrimary)
                    .lineLimit(1)
            }
            .padding(.horizontal, 11)
            .padding(.vertical, 6)
            .background(Color.white)
            .overlay(Capsule().stroke(IOSOpticalTheme.hairline, lineWidth: 1))
            .clipShape(Capsule())
            .shadow(color: Color.black.opacity(0.03), radius: 5, y: 1)
        }
    }

    private var identityAndScanCard: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("本机名称")
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(IOSOpticalTheme.inkSecondary)
                IOSPlatformBadge(platform: .ios)
                Spacer()
                HStack(spacing: 5) {
                    Circle()
                        .fill(IOSOpticalTheme.cobalt)
                        .frame(width: 6, height: 6)
                    Text("后台保活已开启")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundColor(IOSOpticalTheme.iceInk)
                }
                .padding(.horizontal, 9)
                .padding(.vertical, 3.5)
                .background(IOSOpticalTheme.iceWash)
                .overlay(Capsule().stroke(IOSOpticalTheme.iceBorder, lineWidth: 1))
                .clipShape(Capsule())
            }

            HStack(spacing: 8) {
                TextField("输入设备名称", text: $nameInput)
                    .font(.system(size: 14))
                    .foregroundColor(IOSOpticalTheme.inkPrimary)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 10)
                    .background(IOSOpticalTheme.recessedBg)
                    .cornerRadius(12)
                    .overlay(RoundedRectangle(cornerRadius: 12).stroke(IOSOpticalTheme.hairline, lineWidth: 1))

                Button(action: { engine.saveDeviceName(nameInput) }) {
                    Text("保存")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(IOSOpticalTheme.inkPrimary)
                        .padding(.horizontal, 16)
                        .padding(.vertical, 10)
                        .background(IOSOpticalTheme.recessedBg)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
                        .cornerRadius(12)
                }
            }

            Rectangle()
                .fill(Color(red: 0.933, green: 0.949, blue: 0.969))
                .frame(height: 1)

            HStack(spacing: 8) {
                Button(action: { engine.scanNearbyDevices() }) {
                    HStack(spacing: 6) {
                        Image(systemName: "arrow.triangle.2.circlepath")
                            .font(.system(size: 12.5, weight: .semibold))
                        Text(engine.isScanning ? "正在扫描局域网..." : "扫描附近设备")
                    }
                    .font(.system(size: 13.5, weight: .semibold))
                    .foregroundColor(.white)
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, 11)
                    .background(
                        Group {
                            if engine.isScanning {
                                IOSOpticalTheme.cobaltGradient
                            } else {
                                IOSOpticalTheme.inkPrimary
                            }
                        }
                    )
                    .cornerRadius(12)
                    .shadow(
                        color: engine.isScanning ? IOSOpticalTheme.cobalt.opacity(0.26) : Color.black.opacity(0.08),
                        radius: 8,
                        y: 3
                    )
                }
                .animation(.spring(response: 0.34, dampingFraction: 0.8), value: engine.isScanning)

                Button(action: {
                    withAnimation(.spring(response: 0.32, dampingFraction: 0.82)) {
                        showManualIP.toggle()
                    }
                }) {
                    Text("+ 手动 IP")
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundColor(IOSOpticalTheme.inkPrimary)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 11)
                        .background(IOSOpticalTheme.recessedBg)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
                        .cornerRadius(12)
                }
            }

            if showManualIP {
                HStack(spacing: 8) {
                    TextField("输入局域网 IP（如 10.0.0.206）", text: $manualIPInput)
                        .keyboardType(.numbersAndPunctuation)
                        .font(.system(size: 13, design: .monospaced))
                        .foregroundColor(IOSOpticalTheme.inkPrimary)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 10)
                        .background(IOSOpticalTheme.recessedBg)
                        .cornerRadius(12)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(IOSOpticalTheme.hairline, lineWidth: 1))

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
                            .padding(.horizontal, 16)
                            .padding(.vertical, 10)
                            .background(IOSOpticalTheme.cobalt)
                            .cornerRadius(12)
                    }
                }
                .transition(.opacity.combined(with: .move(edge: .top)))
            }
        }
        .padding(18)
        .background(IOSOpticalTheme.cardBg)
        .cornerRadius(18)
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
        .shadow(color: Color.black.opacity(0.045), radius: 14, y: 4)
    }

    private var playersSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("附近设备")
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundColor(IOSOpticalTheme.inkSecondary)
                Spacer()
                Text(engine.nearbyPeers.isEmpty ? "本机 · 0 台附近设备" : "在线 \(1 + engine.nearbyPeers.count) 台（含 \(engine.nearbyPeers.count) 台附近设备）")
                    .font(.system(size: 11.5, design: .monospaced))
                    .foregroundColor(IOSOpticalTheme.inkMuted)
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
            .font(.system(size: 10.5, weight: .semibold))
            .foregroundColor(Color(red: 0.239, green: 0.282, blue: 0.345))
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(IOSOpticalTheme.recessedBg)
            .overlay(RoundedRectangle(cornerRadius: 7).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
            .cornerRadius(7)
    }
}

struct IOSVernierScrubberView: View {
    let value: Double
    let maxValue: Double
    let isPlaying: Bool
    @Binding var isDragging: Bool
    @Binding var dragValue: Double
    let onCommit: (Double) -> Void

    private let tickCount = 41

    var body: some View {
        GeometryReader { geo in
            let w = max(1, geo.size.width)
            let pad: CGFloat = 11
            let usable = max(1, w - pad * 2)
            let safeMax = max(1.0, maxValue)
            let currentVal = isDragging ? dragValue : value
            let ratio = CGFloat(min(1.0, max(0.0, currentVal / safeMax)))
            let thumbX = pad + ratio * usable

            ZStack(alignment: .leading) {
                Canvas { ctx, _ in
                    let trackY: CGFloat = 21
                    let trackRect = CGRect(x: pad, y: trackY - 1.5, width: usable, height: 3)
                    ctx.fill(Path(roundedRect: trackRect, cornerRadius: 1.5), with: .color(Color(red: 0.91, green: 0.933, blue: 0.965)))

                    let fillW = max(0, ratio * usable)
                    if fillW > 0.5 {
                        let fillRect = CGRect(x: pad, y: trackY - 1.5, width: fillW, height: 3)
                        ctx.fill(
                            Path(roundedRect: fillRect, cornerRadius: 1.5),
                            with: .linearGradient(
                                Gradient(colors: [IOSOpticalTheme.cobaltLight, IOSOpticalTheme.cobaltDeep]),
                                startPoint: CGPoint(x: pad, y: trackY),
                                endPoint: CGPoint(x: pad + fillW, y: trackY)
                            )
                        )
                    }

                    for i in 0..<tickCount {
                        let frac = CGFloat(i) / CGFloat(tickCount - 1)
                        let tx = pad + frac * usable
                        let isMajor = (i % 5 == 0)
                        let passed = frac <= ratio + 0.004

                        let edgeDist = min(frac, 1.0 - frac)
                        let alpha = Double(min(1.0, max(0.22, edgeDist / 0.16)))

                        let tickW: CGFloat = isMajor ? 1.5 : 1.0
                        let tickH: CGFloat = isMajor ? 12 : 6
                        let tickY: CGFloat = isMajor ? 3 : 8
                        let rect = CGRect(x: tx - tickW * 0.5, y: tickY, width: tickW, height: tickH)

                        let col: Color
                        if passed {
                            col = isMajor ? IOSOpticalTheme.cobalt : Color(red: 0.475, green: 0.737, blue: 1.0)
                        } else {
                            col = isMajor ? Color(red: 0.729, green: 0.776, blue: 0.839) : Color(red: 0.855, green: 0.886, blue: 0.925)
                        }
                        ctx.fill(Path(roundedRect: rect, cornerRadius: tickW * 0.5), with: .color(col.opacity(alpha)))
                    }
                }
                .allowsHitTesting(false)

                ZStack {
                    Circle()
                        .fill(
                            LinearGradient(
                                colors: [Color.white, Color(red: 0.894, green: 0.949, blue: 1.0)],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                        .overlay(
                            Circle()
                                .stroke(isPlaying || isDragging ? IOSOpticalTheme.cobalt : IOSOpticalTheme.cobaltLight, lineWidth: 1.5)
                        )
                        .shadow(color: Color.black.opacity(0.08), radius: 2, y: 1)
                        .shadow(color: IOSOpticalTheme.cobalt.opacity(isPlaying || isDragging ? 0.36 : 0.18), radius: 6, y: 2)

                    Circle()
                        .fill(IOSOpticalTheme.cobalt)
                        .frame(width: 6, height: 6)
                }
                .frame(width: 19, height: 19)
                .scaleEffect(isDragging ? 1.15 : 1.0)
                .position(x: thumbX, y: 21)
                .animation(.spring(response: 0.25, dampingFraction: 0.72), value: isDragging)
                .allowsHitTesting(false)
            }
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { gesture in
                        let r = Double(min(1.0, max(0.0, (gesture.location.x - pad) / usable)))
                        dragValue = r * safeMax
                        isDragging = true
                    }
                    .onEnded { gesture in
                        let r = Double(min(1.0, max(0.0, (gesture.location.x - pad) / usable)))
                        let finalVal = r * safeMax
                        dragValue = finalVal
                        isDragging = false
                        onCommit(finalVal)
                    }
            )
        }
        .frame(height: 34)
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

    var body: some View {
        let maxDur = max(1.0, player.duration > 0 ? player.duration : 300.0)
        let displayedPos = isDragging ? dragValue : min(maxDur, player.livePosition(nowMs: nowMs))
        let isSelf = subTag == "本机"

        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 8) {
                IOSPlatformBadge(platform: platform)
                Text(deviceName)
                    .font(.system(size: 15, weight: .bold))
                    .foregroundColor(IOSOpticalTheme.inkPrimary)
                    .lineLimit(1)

                HStack(spacing: 4) {
                    if !isSelf {
                        Circle()
                            .fill(IOSOpticalTheme.cobalt)
                            .frame(width: 5.5, height: 5.5)
                    }
                    Text(subTag)
                        .font(.system(size: 10.5, weight: .medium, design: .monospaced))
                        .foregroundColor(IOSOpticalTheme.inkSecondary)
                }
                .padding(.horizontal, 7)
                .padding(.vertical, 3)
                .background(IOSOpticalTheme.recessedBg)
                .cornerRadius(6)

                Spacer()

                if !player.appName.isEmpty {
                    Text(player.appName)
                        .font(.system(size: 10.5, weight: .semibold))
                        .foregroundColor(IOSOpticalTheme.iceInk)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(IOSOpticalTheme.iceWash)
                        .overlay(RoundedRectangle(cornerRadius: 7).stroke(IOSOpticalTheme.iceBorder, lineWidth: 1))
                        .cornerRadius(7)
                        .lineLimit(1)
                }
            }

            HStack(spacing: 8) {
                Circle()
                    .fill(player.isPlaying ? IOSOpticalTheme.cobalt : Color(red: 0.796, green: 0.835, blue: 0.882))
                    .frame(width: 7, height: 7)
                Text(player.displayTrackLine)
                    .font(.system(size: 13.5, weight: .medium))
                    .foregroundColor(player.hasMedia ? IOSOpticalTheme.inkPrimary : IOSOpticalTheme.inkMuted)
                    .lineLimit(1)
            }

            // Control 1: Precision Vernier Progress Scrubber (seek + play on release)
            VStack(spacing: 4) {
                IOSVernierScrubberView(
                    value: min(maxDur, player.livePosition(nowMs: nowMs)),
                    maxValue: maxDur,
                    isPlaying: player.isPlaying,
                    isDragging: $isDragging,
                    dragValue: $dragValue
                ) { val in
                    onCommand("seek", val)
                }

                HStack {
                    Text(iosFormatSeconds(displayedPos))
                        .foregroundColor(player.isPlaying || isDragging ? IOSOpticalTheme.cobalt : IOSOpticalTheme.inkSecondary)
                    Spacer()
                    Text(player.duration > 0 ? iosFormatSeconds(player.duration) : "--:--")
                        .foregroundColor(IOSOpticalTheme.inkMuted)
                }
                .font(.system(size: 11.5, weight: .semibold, design: .monospaced).monospacedDigit())
                .padding(.horizontal, 2)
            }

            // Controls 2, 3, 4: Previous, Play/Pause, Next (Strictly ONLY 4 controls)
            HStack(spacing: 8) {
                Button(action: { onCommand("prev", 0) }) {
                    Label("上一章", systemImage: "backward.end.fill")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(IOSOpticalTheme.inkPrimary)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 11)
                        .background(IOSOpticalTheme.recessedBg)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
                        .cornerRadius(12)
                }

                Button(action: { onCommand("toggle", 0) }) {
                    Label(player.isPlaying ? "暂停" : "播放", systemImage: player.isPlaying ? "pause.fill" : "play.fill")
                        .font(.system(size: 14, weight: .bold))
                        .foregroundColor(.white)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 11)
                        .background(
                            Group {
                                if player.isPlaying {
                                    IOSOpticalTheme.cobaltGradient
                                } else {
                                    IOSOpticalTheme.inkPrimary
                                }
                            }
                        )
                        .cornerRadius(12)
                        .shadow(
                            color: player.isPlaying ? IOSOpticalTheme.cobalt.opacity(0.28) : Color.black.opacity(0.08),
                            radius: 8,
                            y: 3
                        )
                }

                Button(action: { onCommand("next", 0) }) {
                    Label("下一章", systemImage: "forward.end.fill")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(IOSOpticalTheme.inkPrimary)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 11)
                        .background(IOSOpticalTheme.recessedBg)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
                        .cornerRadius(12)
                }
            }
        }
        .padding(18)
        .background(IOSOpticalTheme.cardBg)
        .cornerRadius(18)
        .overlay(
            RoundedRectangle(cornerRadius: 18)
                .stroke(player.isPlaying ? IOSOpticalTheme.activeHairline : IOSOpticalTheme.hairline, lineWidth: player.isPlaying ? 1.2 : 1)
        )
        .shadow(color: Color.black.opacity(0.045), radius: 12, y: 3)
        .shadow(color: IOSOpticalTheme.cobalt.opacity(player.isPlaying ? 0.10 : 0.0), radius: 18, y: 6)
        .animation(.spring(response: 0.36, dampingFraction: 0.8), value: player.isPlaying)
    }
}
