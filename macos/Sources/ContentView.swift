import SwiftUI
import AppKit

// MARK: - Dinggao Optical Light Tokens
private enum OpticalTheme {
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

struct ContentView: View {
    @ObservedObject var engine: SyncEngine
    @State private var nameInput: String = ""
    @State private var showManualIP: Bool = false
    @State private var manualIPInput: String = ""
    @State private var manualIPStatus: String = "直连"

    var body: some View {
        ZStack {
            OpticalTheme.stageBg.ignoresSafeArea()
            ScrollView {
                VStack(spacing: 16) {
                    headerBar
                    identityAndScanCard
                    playersSection
                }
                .padding(.horizontal, 22)
                .padding(.vertical, 20)
            }
        }
        .preferredColorScheme(.light)
        .frame(minWidth: 500, idealWidth: 550, minHeight: 680, idealHeight: 760)
        .onAppear {
            nameInput = engine.deviceName
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            // Optical porcelain dial + liquid-glass cobalt lens mark
            ZStack {
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(Color.white)
                    .frame(width: 40, height: 40)
                    .overlay(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .stroke(OpticalTheme.hairline, lineWidth: 1)
                    )
                    .shadow(color: Color.black.opacity(0.05), radius: 6, y: 2)

                Circle()
                    .stroke(Color(red: 0.863, green: 0.898, blue: 0.945), lineWidth: 1)
                    .frame(width: 28, height: 28)

                Circle()
                    .fill(OpticalTheme.cobaltGradient)
                    .frame(width: 18, height: 18)
                    .shadow(color: OpticalTheme.cobalt.opacity(0.32), radius: 5, y: 2)

                Image(systemName: "play.fill")
                    .font(.system(size: 7.5, weight: .bold))
                    .foregroundColor(.white)
                    .offset(x: 0.8)
            }

            VStack(alignment: .leading, spacing: 2) {
                Text("局域网媒体控制")
                    .font(.system(size: 17, weight: .bold))
                    .foregroundColor(OpticalTheme.inkPrimary)
                Text("LAN MEDIA · 发现即控 · 零配对直连")
                    .font(.system(size: 10.5, weight: .medium))
                    .foregroundColor(OpticalTheme.inkMuted)
            }

            Spacer()

            HStack(spacing: 6) {
                Circle()
                    .fill(OpticalTheme.cobalt)
                    .frame(width: 7, height: 7)
                Text(engine.displayedLanName)
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .lineLimit(1)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 6.5)
            .background(Color.white)
            .overlay(Capsule().stroke(OpticalTheme.hairline, lineWidth: 1))
            .clipShape(Capsule())
            .shadow(color: Color.black.opacity(0.03), radius: 5, y: 1)
        }
    }

    private var identityAndScanCard: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                HStack(spacing: 8) {
                    Text("本机名称")
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundColor(OpticalTheme.inkSecondary)
                    PlatformBadge(platform: .macos)
                }
                Spacer()
                Toggle(isOn: Binding(
                    get: { engine.autoStartEnabled },
                    set: { engine.setAutoStart($0) }
                )) {
                    Text("开机静默自启")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundColor(OpticalTheme.inkSecondary)
                }
                .toggleStyle(.switch)
                .tint(OpticalTheme.cobalt)
                .controlSize(.small)
            }

            HStack(spacing: 8) {
                TextField("输入设备名称（如：书房 MacBook）", text: $nameInput)
                    .textFieldStyle(.plain)
                    .font(.system(size: 13.5))
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 9)
                    .background(OpticalTheme.recessedBg)
                    .cornerRadius(12)
                    .overlay(RoundedRectangle(cornerRadius: 12).stroke(OpticalTheme.hairline, lineWidth: 1))
                    .onSubmit { engine.saveDeviceName(nameInput) }

                Button(action: { engine.saveDeviceName(nameInput) }) {
                    Text("保存")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(OpticalTheme.inkPrimary)
                        .padding(.horizontal, 16)
                        .padding(.vertical, 9)
                        .background(OpticalTheme.recessedBg)
                        .cornerRadius(12)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(OpticalTheme.hairline, lineWidth: 1))
                }
                .buttonStyle(.plain)
            }

            Rectangle()
                .fill(Color(red: 0.933, green: 0.949, blue: 0.969))
                .frame(height: 1)

            // LocalSend-style Scan & Optional Manual IP
            HStack(spacing: 8) {
                Button(action: { engine.scanNearbyDevices() }) {
                    HStack(spacing: 7) {
                        Image(systemName: "arrow.triangle.2.circlepath")
                            .font(.system(size: 12.5, weight: .semibold))
                        Text(engine.isScanning ? "正在扫描局域网..." : "扫描附近设备")
                    }
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundColor(.white)
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, 10)
                    .background(
                        Group {
                            if engine.isScanning {
                                OpticalTheme.cobaltGradient
                            } else {
                                OpticalTheme.inkPrimary
                            }
                        }
                    )
                    .cornerRadius(12)
                    .shadow(
                        color: engine.isScanning ? OpticalTheme.cobalt.opacity(0.24) : Color.black.opacity(0.08),
                        radius: 8,
                        y: 3
                    )
                }
                .buttonStyle(.plain)
                .animation(.spring(response: 0.34, dampingFraction: 0.8), value: engine.isScanning)

                Button(action: {
                    withAnimation(.spring(response: 0.32, dampingFraction: 0.82)) {
                        showManualIP.toggle()
                    }
                }) {
                    Text("+ 手动 IP")
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundColor(OpticalTheme.inkPrimary)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 10)
                        .background(OpticalTheme.recessedBg)
                        .cornerRadius(12)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(OpticalTheme.hairline, lineWidth: 1))
                }
                .buttonStyle(.plain)
            }

            if showManualIP {
                HStack(spacing: 8) {
                    TextField("输入局域网设备 IP（如 10.0.0.149）", text: $manualIPInput)
                        .textFieldStyle(.plain)
                        .font(.system(size: 13, design: .monospaced))
                        .foregroundColor(OpticalTheme.inkPrimary)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 9)
                        .background(OpticalTheme.recessedBg)
                        .cornerRadius(12)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(OpticalTheme.hairline, lineWidth: 1))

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
                            .padding(.vertical, 9)
                            .background(OpticalTheme.cobalt)
                            .cornerRadius(12)
                    }
                    .buttonStyle(.plain)
                }
                .transition(.opacity.combined(with: .move(edge: .top)))
            }
        }
        .padding(18)
        .background(OpticalTheme.cardBg)
        .cornerRadius(18)
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(OpticalTheme.hairline, lineWidth: 1))
        .shadow(color: Color.black.opacity(0.045), radius: 14, y: 4)
    }

    private var playersSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("附近设备")
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundColor(OpticalTheme.inkSecondary)
                Spacer()
                Text(engine.nearbyPeers.isEmpty ? "本机 · 0 台附近设备" : "在线 \(1 + engine.nearbyPeers.count) 台（含 \(engine.nearbyPeers.count) 台附近设备）")
                    .font(.system(size: 11.5, design: .monospaced))
                    .foregroundColor(OpticalTheme.inkMuted)
            }
            .padding(.horizontal, 4)

            PlayerCardView(
                deviceName: engine.deviceName,
                platform: .macos,
                subTag: "本机",
                player: engine.localPlayer,
                nowMs: engine.uiTick,
                onCommand: { action, pos in
                    engine.sendCommand(to: engine.deviceId, action: action, position: pos)
                }
            )

            ForEach(engine.nearbyPeers) { peer in
                PlayerCardView(
                    deviceName: peer.alias,
                    platform: peer.platform,
                    subTag: peer.ip.isEmpty ? "局域网" : peer.ip,
                    player: peer.player,
                    nowMs: engine.uiTick,
                    onCommand: { action, pos in
                        engine.sendCommand(to: peer.id, action: action, position: pos)
                    }
                )
            }
        }
    }
}

struct PlatformBadge: View {
    let platform: PlatformType

    var body: some View {
        Text(platform.displayName)
            .font(.system(size: 10.5, weight: .semibold))
            .foregroundColor(Color(red: 0.239, green: 0.282, blue: 0.345))
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(OpticalTheme.recessedBg)
            .overlay(RoundedRectangle(cornerRadius: 7).stroke(OpticalTheme.hairline, lineWidth: 1))
            .cornerRadius(7)
    }
}

/// Dinggao Precision Vernier Caliper Scrubber:
/// Rhythmic every-5th-tick scale with edge alpha fade-out, cobalt focus illumination,
/// and a tactile optical liquid-glass bead thumb with damped spring scaling.
struct VernierScrubberView: View {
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
            let pad: CGFloat = 10
            let usable = max(1, w - pad * 2)
            let safeMax = max(1.0, maxValue)
            let currentVal = isDragging ? dragValue : value
            let ratio = CGFloat(min(1.0, max(0.0, currentVal / safeMax)))
            let thumbX = pad + ratio * usable

            ZStack(alignment: .leading) {
                // Precision rhythmic tick marks (every 5th tick elongated & stronger; edge fade-out)
                Canvas { ctx, size in
                    let trackY: CGFloat = 19
                    let trackRect = CGRect(x: pad, y: trackY - 1.5, width: usable, height: 3)
                    ctx.fill(Path(roundedRect: trackRect, cornerRadius: 1.5), with: .color(Color(red: 0.91, green: 0.933, blue: 0.965)))

                    let fillW = max(0, ratio * usable)
                    if fillW > 0.5 {
                        let fillRect = CGRect(x: pad, y: trackY - 1.5, width: fillW, height: 3)
                        ctx.fill(
                            Path(roundedRect: fillRect, cornerRadius: 1.5),
                            with: .linearGradient(
                                Gradient(colors: [OpticalTheme.cobaltLight, OpticalTheme.cobaltDeep]),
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
                        let tickY: CGFloat = isMajor ? 2 : 7
                        let rect = CGRect(x: tx - tickW * 0.5, y: tickY, width: tickW, height: tickH)

                        let col: Color
                        if passed {
                            col = isMajor ? OpticalTheme.cobalt : Color(red: 0.475, green: 0.737, blue: 1.0)
                        } else {
                            col = isMajor ? Color(red: 0.729, green: 0.776, blue: 0.839) : Color(red: 0.855, green: 0.886, blue: 0.925)
                        }
                        ctx.fill(Path(roundedRect: rect, cornerRadius: tickW * 0.5), with: .color(col.opacity(alpha)))
                    }
                }
                .allowsHitTesting(false)

                // Optical Liquid-Glass Bead Thumb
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
                                .stroke(isPlaying || isDragging ? OpticalTheme.cobalt : OpticalTheme.cobaltLight, lineWidth: 1.5)
                        )
                        .shadow(color: Color.black.opacity(0.08), radius: 2, y: 1)
                        .shadow(color: OpticalTheme.cobalt.opacity(isPlaying || isDragging ? 0.36 : 0.18), radius: 6, y: 2)

                    Circle()
                        .fill(OpticalTheme.cobalt)
                        .frame(width: 6, height: 6)
                }
                .frame(width: 18, height: 18)
                .scaleEffect(isDragging ? 1.14 : 1.0)
                .position(x: thumbX, y: 19)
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
        .frame(height: 30)
    }
}

struct PlayerCardView: View {
    let deviceName: String
    let platform: PlatformType
    let subTag: String
    let player: PlayerState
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
                PlatformBadge(platform: platform)
                Text(deviceName)
                    .font(.system(size: 15, weight: .bold))
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .lineLimit(1)

                HStack(spacing: 4) {
                    if !isSelf {
                        Circle()
                            .fill(OpticalTheme.cobalt)
                            .frame(width: 5.5, height: 5.5)
                    }
                    Text(subTag)
                        .font(.system(size: 10.5, weight: .medium, design: .monospaced))
                        .foregroundColor(OpticalTheme.inkSecondary)
                }
                .padding(.horizontal, 7)
                .padding(.vertical, 3)
                .background(OpticalTheme.recessedBg)
                .cornerRadius(6)

                Spacer()

                if !player.appName.isEmpty {
                    Text(player.appName)
                        .font(.system(size: 10.5, weight: .semibold))
                        .foregroundColor(OpticalTheme.iceInk)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(OpticalTheme.iceWash)
                        .overlay(RoundedRectangle(cornerRadius: 7).stroke(OpticalTheme.iceBorder, lineWidth: 1))
                        .cornerRadius(7)
                }
            }

            HStack(spacing: 8) {
                Circle()
                    .fill(player.isPlaying ? OpticalTheme.cobalt : Color(red: 0.796, green: 0.835, blue: 0.882))
                    .frame(width: 7, height: 7)
                Text(player.displayTrackLine)
                    .font(.system(size: 13.5, weight: .medium))
                    .foregroundColor(player.hasMedia ? OpticalTheme.inkPrimary : OpticalTheme.inkMuted)
                    .lineLimit(1)
            }

            // Control 1: Precision Vernier Progress Scrubber (seeks & starts playback on release)
            VStack(spacing: 4) {
                VernierScrubberView(
                    value: min(maxDur, player.livePosition(nowMs: nowMs)),
                    maxValue: maxDur,
                    isPlaying: player.isPlaying,
                    isDragging: $isDragging,
                    dragValue: $dragValue,
                    onCommit: { val in
                        onCommand("seek", val)
                    }
                )

                HStack {
                    Text(formatSeconds(displayedPos))
                        .foregroundColor(player.isPlaying || isDragging ? OpticalTheme.cobalt : OpticalTheme.inkSecondary)
                    Spacer()
                    Text(player.duration > 0 ? formatSeconds(player.duration) : "--:--")
                        .foregroundColor(OpticalTheme.inkMuted)
                }
                .font(.system(size: 11.5, weight: .semibold, design: .monospaced).monospacedDigit())
                .padding(.horizontal, 2)
            }

            // Controls 2, 3, 4: Previous, Play/Pause, Next (Strictly ONLY 4 controls total!)
            HStack(spacing: 8) {
                Button(action: { onCommand("prev", 0) }) {
                    Label("上一章", systemImage: "backward.end.fill")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(OpticalTheme.inkPrimary)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 10)
                        .background(OpticalTheme.recessedBg)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(OpticalTheme.hairline, lineWidth: 1))
                        .cornerRadius(12)
                }
                .buttonStyle(.plain)

                Button(action: { onCommand("toggle", 0) }) {
                    Label(player.isPlaying ? "暂停" : "播放", systemImage: player.isPlaying ? "pause.fill" : "play.fill")
                        .font(.system(size: 13.5, weight: .bold))
                        .foregroundColor(.white)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 10)
                        .background(
                            Group {
                                if player.isPlaying {
                                    OpticalTheme.cobaltGradient
                                } else {
                                    OpticalTheme.inkPrimary
                                }
                            }
                        )
                        .cornerRadius(12)
                        .shadow(
                            color: player.isPlaying ? OpticalTheme.cobalt.opacity(0.28) : Color.black.opacity(0.08),
                            radius: 8,
                            y: 3
                        )
                }
                .buttonStyle(.plain)

                Button(action: { onCommand("next", 0) }) {
                    Label("下一章", systemImage: "forward.end.fill")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(OpticalTheme.inkPrimary)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 10)
                        .background(OpticalTheme.recessedBg)
                        .overlay(RoundedRectangle(cornerRadius: 12).stroke(OpticalTheme.hairline, lineWidth: 1))
                        .cornerRadius(12)
                }
                .buttonStyle(.plain)
            }
        }
        .padding(18)
        .background(OpticalTheme.cardBg)
        .cornerRadius(18)
        .overlay(
            RoundedRectangle(cornerRadius: 18)
                .stroke(player.isPlaying ? OpticalTheme.activeHairline : OpticalTheme.hairline, lineWidth: player.isPlaying ? 1.2 : 1)
        )
        // Dinggao two-layer shadow: soft neutral ambient + subtle cool ice-blue transmitted glow when playing
        .shadow(color: Color.black.opacity(0.045), radius: 12, y: 3)
        .shadow(color: OpticalTheme.cobalt.opacity(player.isPlaying ? 0.10 : 0.0), radius: 18, y: 6)
        .animation(.spring(response: 0.36, dampingFraction: 0.8), value: player.isPlaying)
    }
}
