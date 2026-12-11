import Foundation
import SwiftUI

// MARK: - Warm Listening Room Tokens (Anthropic/Oura Ivory Paper + Terracotta + Sage)
enum OpticalTheme {
    static let stageBg = Color(red: 0.957, green: 0.937, blue: 0.902)        // #F4EFE6
    static let deckTop = Color(red: 1.0, green: 0.992, blue: 0.973)          // #FFFDF8
    static let deckBottom = Color(red: 0.980, green: 0.965, blue: 0.933)     // #FAF6EE
    static let recessedWell = Color(red: 0.925, green: 0.898, blue: 0.847)   // #ECE5D8
    static let hairline = Color(red: 0.886, green: 0.855, blue: 0.796)       // #E2DACB
    static let activeHairline = Color(red: 0.851, green: 0.576, blue: 0.459) // #D99375

    static let inkPrimary = Color(red: 0.110, green: 0.098, blue: 0.090)     // #1C1917
    static let inkSecondary = Color(red: 0.388, green: 0.361, blue: 0.322)   // #635C52
    static let inkMuted = Color(red: 0.588, green: 0.557, blue: 0.510)       // #968E82

    static let terracotta = Color(red: 0.851, green: 0.396, blue: 0.231)     // #D9653B
    static let terracottaLight = Color(red: 0.906, green: 0.506, blue: 0.353)// #E7815A
    static let terracottaDeep = Color(red: 0.737, green: 0.302, blue: 0.149) // #BC4D26
    static let sage = Color(red: 0.294, green: 0.514, blue: 0.380)           // #4B8361

    static var deckGradient: LinearGradient {
        LinearGradient(colors: [deckTop, deckBottom], startPoint: .top, endPoint: .bottom)
    }

    static var oatKeycapGradient: LinearGradient {
        LinearGradient(
            colors: [Color(red: 0.980, green: 0.965, blue: 0.933), Color(red: 0.937, green: 0.910, blue: 0.855)],
            startPoint: .top,
            endPoint: .bottom
        )
    }

    static var espressoGradient: LinearGradient {
        LinearGradient(
            colors: [Color(red: 0.165, green: 0.149, blue: 0.137), Color(red: 0.094, green: 0.082, blue: 0.075)],
            startPoint: .top,
            endPoint: .bottom
        )
    }

    static var terracottaGradient: LinearGradient {
        LinearGradient(colors: [terracottaLight, terracotta, terracottaDeep], startPoint: .topLeading, endPoint: .bottomTrailing)
    }
}

/// Physical 3D Keycap press depression (PostHog / Braun tactile switch feel)
struct KeycapPressStyle: ButtonStyle {
    let cornerRadius: CGFloat
    let lipColor: Color
    let pressedDrop: CGFloat

    init(cornerRadius: CGFloat = 14, lipColor: Color = Color(red: 0.839, green: 0.800, blue: 0.729), pressedDrop: CGFloat = 1.6) {
        self.cornerRadius = cornerRadius
        self.lipColor = lipColor
        self.pressedDrop = pressedDrop
    }

    func makeBody(configuration: Configuration) -> some View {
        let drop = configuration.isPressed ? pressedDrop : 0
        let lipHeight: CGFloat = configuration.isPressed ? 0.8 : 2.6

        configuration.label
            .background(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .fill(lipColor)
                    .offset(y: lipHeight)
            )
            .offset(y: drop)
            .animation(.spring(response: 0.18, dampingFraction: 0.75), value: configuration.isPressed)
    }
}

/// Mathematically centered 2-fold 180-degree symmetric dual-arc refresh glyph (zero offset, zero wobble)
struct SymmetricRefreshGlyph: View {
    let color: Color

    var body: some View {
        Canvas { ctx, size in
            let s = min(size.width, size.height)
            let scale = s / 16.0
            let ox = (size.width - s) * 0.5
            let oy = (size.height - s) * 0.5
            func pt(_ x: CGFloat, _ y: CGFloat) -> CGPoint {
                CGPoint(x: ox + x * scale, y: oy + y * scale)
            }

            let center = pt(8, 8)
            let r = 4.8 * scale

            var path = Path()
            // Top-right arc: 205 deg -> 340 deg
            path.addArc(center: center, radius: r, startAngle: .degrees(205), endAngle: .degrees(340), clockwise: false)
            // Top-right arrowhead
            path.move(to: pt(12.9, 3.7))
            path.addLine(to: pt(12.55, 6.35))
            path.addLine(to: pt(9.9, 6.1))
            // Bottom-left symmetric arc: 25 deg -> 160 deg
            path.move(to: pt(12.35, 10.03))
            path.addArc(center: center, radius: r, startAngle: .degrees(25), endAngle: .degrees(160), clockwise: false)
            // Bottom-left symmetric arrowhead
            path.move(to: pt(3.1, 12.3))
            path.addLine(to: pt(3.45, 9.65))
            path.addLine(to: pt(6.1, 9.9))

            ctx.stroke(
                path,
                with: .color(color),
                style: StrokeStyle(lineWidth: 1.55 * scale, lineCap: .round, lineJoin: .round)
            )
        }
        .frame(width: 16, height: 16)
    }
}

/// Live Spinning Vinyl Platter + Spring-Pivoting Articulated Tonearm (Foreground-only 60fps)
struct VinylTurntableView: View {
    let isPlaying: Bool
    let time: Double
    let animationsActive: Bool

    var body: some View {
        let platterDeg: Double = (isPlaying && animationsActive)
            ? (time * 95.0).truncatingRemainder(dividingBy: 360.0)
            : 0.0

        ZStack(alignment: .topLeading) {
            // Recessed oat-linen platter well
            Circle()
                .fill(Color(red: 0.922, green: 0.894, blue: 0.843))
                .overlay(Circle().stroke(Color(red: 0.867, green: 0.831, blue: 0.769), lineWidth: 1))
                .frame(width: 66, height: 66)
                .offset(x: 0, y: 1)

            // Rotating Matte Charcoal Vinyl Platter
            ZStack {
                Circle()
                    .fill(
                        LinearGradient(
                            colors: [Color(red: 0.180, green: 0.165, blue: 0.149), Color(red: 0.102, green: 0.090, blue: 0.082)],
                            startPoint: .topLeading,
                            endPoint: .bottomTrailing
                        )
                    )
                    .overlay(Circle().stroke(Color(red: 0.247, green: 0.227, blue: 0.208), lineWidth: 0.9))
                    .shadow(color: Color.black.opacity(0.22), radius: 5, y: 2)

                // Engraved concentric micro-grooves
                ForEach([52.0, 46.0, 40.0, 34.0], id: \.self) { d in
                    Circle()
                        .stroke(Color(red: 0.235, green: 0.216, blue: 0.196).opacity(0.55), lineWidth: 0.65)
                        .frame(width: d, height: d)
                }

                // Subtle anisotropic diagonal light sheen
                Canvas { ctx, size in
                    let c = CGPoint(x: size.width * 0.5, y: size.height * 0.5)
                    let r = size.width * 0.47
                    var p = Path()
                    p.move(to: c)
                    p.addArc(center: c, radius: r, startAngle: .degrees(-135), endAngle: .degrees(-98), clockwise: false)
                    p.closeSubpath()
                    p.move(to: c)
                    p.addArc(center: c, radius: r, startAngle: .degrees(45), endAngle: .degrees(82), clockwise: false)
                    p.closeSubpath()
                    ctx.fill(p, with: .color(Color(red: 1.0, green: 0.965, blue: 0.910).opacity(0.10)))
                }

                // Terracotta / Warm-Stone Paper Record Label
                Circle()
                    .fill(
                        isPlaying
                            ? OpticalTheme.terracottaGradient
                            : LinearGradient(
                                colors: [Color(red: 0.796, green: 0.761, blue: 0.710), Color(red: 0.737, green: 0.698, blue: 0.643)],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                    )
                    .frame(width: 24, height: 24)

                Circle()
                    .stroke(Color(red: 0.980, green: 0.961, blue: 0.922).opacity(0.55), lineWidth: 0.9)
                    .frame(width: 17, height: 17)

                // Label index dot (makes vinyl spin unmistakably legible)
                Circle()
                    .fill(Color(red: 0.980, green: 0.961, blue: 0.922).opacity(0.92))
                    .frame(width: 2.6, height: 2.6)
                    .offset(y: -7.5)

                // Ivory Center Spindle & Pin
                Circle()
                    .fill(Color(red: 0.980, green: 0.965, blue: 0.933))
                    .frame(width: 7.5, height: 7.5)
                Circle()
                    .fill(Color(red: 0.169, green: 0.153, blue: 0.141))
                    .frame(width: 3.2, height: 3.2)
            }
            .frame(width: 60, height: 60)
            .rotationEffect(.degrees(platterDeg))
            .offset(x: 3, y: 4)

            // Articulated Brushed Champagne Tonearm pivoting smoothly onto the record
            ZStack(alignment: .topLeading) {
                Path { p in
                    p.move(to: CGPoint(x: 62, y: 11))
                    p.addLine(to: CGPoint(x: 60, y: 36))
                    p.addLine(to: CGPoint(x: 51, y: 46))
                }
                .stroke(Color(red: 0.847, green: 0.812, blue: 0.753), style: StrokeStyle(lineWidth: 2.6, lineCap: .round, lineJoin: .round))
                .shadow(color: Color.black.opacity(0.24), radius: 2.5, y: 1.5)

                Path { p in
                    p.move(to: CGPoint(x: 62, y: 11))
                    p.addLine(to: CGPoint(x: 60, y: 36))
                    p.addLine(to: CGPoint(x: 51, y: 46))
                }
                .stroke(Color(red: 1.0, green: 0.984, blue: 0.949), style: StrokeStyle(lineWidth: 0.9, lineCap: .round, lineJoin: .round))

                RoundedRectangle(cornerRadius: 2.5, style: .continuous)
                    .fill(Color(red: 0.969, green: 0.949, blue: 0.910))
                    .overlay(RoundedRectangle(cornerRadius: 2.5).stroke(Color(red: 0.773, green: 0.733, blue: 0.682), lineWidth: 0.9))
                    .frame(width: 7.5, height: 11.5)
                    .rotationEffect(.degrees(40))
                    .offset(x: 46.5, y: 41.5)
            }
            .frame(width: 74, height: 68)
            .rotationEffect(.degrees(isPlaying ? 6 : -24), anchor: UnitPoint(x: 62.0 / 74.0, y: 11.0 / 68.0))
            .animation(.spring(response: 0.48, dampingFraction: 0.76), value: isPlaying)

            // Stationary Tonearm Gimbal Pivot Base
            ZStack {
                Circle()
                    .fill(Color(red: 0.961, green: 0.937, blue: 0.890))
                    .overlay(Circle().stroke(Color(red: 0.831, green: 0.796, blue: 0.725), lineWidth: 1.1))
                    .shadow(color: Color.black.opacity(0.14), radius: 2.5, y: 1)
                Circle()
                    .fill(isPlaying ? OpticalTheme.terracotta : Color(red: 0.710, green: 0.675, blue: 0.627))
                    .frame(width: 5, height: 5)
            }
            .frame(width: 14, height: 14)
            .offset(x: 55, y: 4)
        }
        .frame(width: 74, height: 68)
    }
}

/// Warm Analog Vernier Tape Scrubber
struct VernierDeckScrubber: View {
    let value: Double
    let maxValue: Double
    let isPlaying: Bool
    let animationsActive: Bool
    let time: Double
    @Binding var isDragging: Bool
    @Binding var dragValue: Double
    let onCommit: (Double) -> Void

    @State private var isHovering = false
    private let tickCount = 45

    var body: some View {
        GeometryReader { geo in
            let w = max(1, geo.size.width)
            let pad: CGFloat = 10
            let usable = max(1, w - pad * 2)
            let safeMax = max(1.0, maxValue)
            let currentVal = isDragging ? dragValue : value
            let ratio = CGFloat(min(1.0, max(0.0, currentVal / safeMax)))
            let thumbX = pad + ratio * usable
            let breath = (isPlaying && animationsActive)
                ? (0.5 + 0.5 * sin(time * (2.0 * Double.pi / 5.0)))
                : 0.0

            ZStack(alignment: .leading) {
                Canvas { ctx, _ in
                    let trackY: CGFloat = 22
                    let trackRect = CGRect(x: pad, y: trackY - 1.75, width: usable, height: 3.5)
                    ctx.fill(
                        Path(roundedRect: trackRect, cornerRadius: 1.75),
                        with: .color(Color(red: 0.910, green: 0.878, blue: 0.827))
                    )

                    let fillW = max(0, ratio * usable)
                    if fillW > 0.5 {
                        let fillRect = CGRect(x: pad, y: trackY - 1.75, width: fillW, height: 3.5)
                        ctx.fill(
                            Path(roundedRect: fillRect, cornerRadius: 1.75),
                            with: .linearGradient(
                                Gradient(colors: [OpticalTheme.terracottaLight, OpticalTheme.terracotta, OpticalTheme.terracottaDeep]),
                                startPoint: CGPoint(x: pad, y: trackY),
                                endPoint: CGPoint(x: pad + fillW, y: trackY)
                            )
                        )
                    }

                    for i in 0..<tickCount {
                        let frac = CGFloat(i) / CGFloat(tickCount - 1)
                        let tx = pad + frac * usable
                        let major = (i % 5 == 0)
                        let passed = frac <= ratio + 0.004

                        let edgeDist = min(frac, 1.0 - frac)
                        let tEdge = Double(min(1.0, max(0.0, edgeDist / 0.18)))
                        let edgeAlpha = 0.16 + 0.84 * (0.5 - 0.5 * cos(tEdge * Double.pi))

                        let distToLens = abs(frac - ratio)
                        let nearLens = max(0, 1.0 - distToLens / 0.075)

                        let tickW: CGFloat = major ? 1.5 : 1.0
                        let h: CGFloat = (major ? 12.5 : 6.0) + nearLens * 2.4
                        let y: CGFloat = (major ? 2.5 : 7.5) - nearLens * 1.1
                        let rect = CGRect(x: tx - tickW * 0.5, y: y, width: tickW, height: h)

                        let col: Color
                        if passed {
                            col = major ? OpticalTheme.terracotta : Color(red: 0.902, green: 0.616, blue: 0.510)
                        } else {
                            col = major ? Color(red: 0.753, green: 0.714, blue: 0.655) : Color(red: 0.867, green: 0.835, blue: 0.780)
                        }
                        ctx.fill(
                            Path(roundedRect: rect, cornerRadius: tickW * 0.5),
                            with: .color(col.opacity(min(1.0, edgeAlpha + Double(nearLens) * 0.25)))
                        )
                    }
                }
                .allowsHitTesting(false)

                ZStack {
                    Circle()
                        .fill(
                            LinearGradient(
                                colors: [Color(red: 1.0, green: 0.992, blue: 0.976), Color(red: 0.961, green: 0.925, blue: 0.878)],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                        .overlay(
                            Circle()
                                .stroke(isPlaying || isDragging ? OpticalTheme.terracotta : Color(red: 0.851, green: 0.627, blue: 0.537), lineWidth: 1.5)
                        )
                        .shadow(color: Color.black.opacity(0.08), radius: 2, y: 1)
                        .shadow(
                            color: OpticalTheme.terracotta.opacity(isDragging ? 0.36 : (isPlaying ? 0.20 + breath * 0.12 : 0.10)),
                            radius: isDragging ? 9 : CGFloat(5 + breath * 3),
                            y: 2
                        )

                    Circle()
                        .fill(OpticalTheme.terracotta)
                        .frame(width: 5.5, height: 5.5)
                }
                .frame(width: 19, height: 19)
                .scaleEffect(isDragging ? 1.18 : (isHovering ? 1.07 : 1.0))
                .position(x: thumbX, y: 22)
                .animation(.spring(response: 0.24, dampingFraction: 0.74), value: isDragging)
                .animation(.spring(response: 0.24, dampingFraction: 0.74), value: isHovering)
                .animation((isDragging || isPlaying) ? nil : .spring(response: 0.28, dampingFraction: 0.84), value: ratio)
                .allowsHitTesting(false)
            }
            .contentShape(Rectangle())
            .onHover { hovering in isHovering = hovering }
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

/// Sculpted Warm Listening Room Turntable Deck Card
struct AudioDeckCard: View {
    let deviceName: String
    let platform: PlatformType
    let subTag: String
    let primaryPlayer: PlayerState
    let sources: [PlayerState]
    let nowMs: Int64
    let animationsActive: Bool
    let onCommand: (String, Double, String?) -> Void

    @State private var isDragging = false
    @State private var dragValue: Double = 0
    @State private var selectedSourceId: String? = nil

    private var effectiveSources: [PlayerState] {
        sources.isEmpty ? [primaryPlayer] : sources
    }

    private var activePlayer: PlayerState {
        let list = effectiveSources
        if let sel = selectedSourceId,
           let matched = list.first(where: { $0.effectiveSourceId == sel }) {
            return matched
        }
        return list.first(where: { $0.isPlaying }) ?? primaryPlayer
    }

    var body: some View {
        let current = activePlayer
        let shouldRunTimeline = animationsActive && (current.isPlaying || isDragging)

        TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: !shouldRunTimeline)) { timeline in
            let t = timeline.date.timeIntervalSinceReferenceDate
            let frameNowMs = shouldRunTimeline ? Int64(timeline.date.timeIntervalSince1970 * 1000) : nowMs
            deckBody(time: t, frameNowMs: frameNowMs, player: current)
        }
    }

    private func deckBody(time: Double, frameNowMs: Int64, player: PlayerState) -> some View {
        let list = effectiveSources
        let activeKey = player.effectiveSourceId
        let maxDur = max(1.0, player.duration > 0 ? player.duration : 300.0)
        let displayedPos = isDragging ? dragValue : min(maxDur, player.livePosition(nowMs: frameNowMs))
        let breath = (player.isPlaying && animationsActive)
            ? (0.5 + 0.5 * sin(time * (2.0 * Double.pi / 5.0)))
            : 0.0

        let titleDisplay: String = {
            if !player.hasMedia && player.title.isEmpty && player.appName.isEmpty { return "等待唱片落针" }
            return !player.title.isEmpty ? player.title : (player.isPlaying ? "正在播放" : "已暂停")
        }()

        let artistDisplay: String = {
            if !player.hasMedia && player.title.isEmpty && player.appName.isEmpty { return "在任意设备上播放音乐或有声书即可同步" }
            if !player.artist.isEmpty { return player.artist }
            if !player.appName.isEmpty { return player.appName }
            return player.isPlaying ? "正在播放" : "已暂停"
        }()

        return VStack(alignment: .leading, spacing: 0) {
            // Option 1: Recessed Oat-Linen In-Card Source Switcher (shown ONLY when >= 2 active sources)
            if list.count >= 2 {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 4) {
                        ForEach(list, id: \.effectiveSourceId) { src in
                            let key = src.effectiveSourceId
                            let isSelected = (key == activeKey)
                            Button(action: {
                                withAnimation(.spring(response: 0.28, dampingFraction: 0.82)) {
                                    selectedSourceId = key
                                }
                            }) {
                                HStack(spacing: 5.5) {
                                    Circle()
                                        .fill(src.isPlaying ? OpticalTheme.terracotta : Color(red: 0.722, green: 0.690, blue: 0.639))
                                        .frame(width: 6, height: 6)
                                    Text(src.appName.isEmpty ? "音源" : src.appName)
                                        .font(.system(size: 11.5, weight: isSelected ? .semibold : .medium))
                                        .foregroundColor(isSelected ? OpticalTheme.inkPrimary : OpticalTheme.inkSecondary)
                                        .lineLimit(1)
                                }
                                .padding(.horizontal, 10)
                                .padding(.vertical, 5)
                                .background(isSelected ? OpticalTheme.deckTop : Color.clear)
                                .overlay(
                                    RoundedRectangle(cornerRadius: 8.5, style: .continuous)
                                        .stroke(isSelected ? (src.isPlaying ? OpticalTheme.activeHairline : OpticalTheme.hairline) : Color.clear, lineWidth: 1)
                                )
                                .clipShape(RoundedRectangle(cornerRadius: 8.5, style: .continuous))
                                .shadow(color: isSelected ? Color.black.opacity(0.06) : Color.clear, radius: 3, y: 1)
                            }
                            .buttonStyle(.plain)
                        }
                    }
                    .padding(3)
                }
                .background(OpticalTheme.recessedWell)
                .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(OpticalTheme.hairline, lineWidth: 1))
                .clipShape(RoundedRectangle(cornerRadius: 11, style: .continuous))
                .padding(.bottom, 13)
            }

            // Hero Row: Live Vinyl Turntable + Editorial Serif Track Typography
            HStack(alignment: .center, spacing: 14) {
                VinylTurntableView(isPlaying: player.isPlaying, time: time, animationsActive: animationsActive)

                VStack(alignment: .leading, spacing: 0) {
                    HStack(spacing: 7) {
                        Circle()
                            .fill(player.isPlaying ? OpticalTheme.terracotta : (subTag == "本机" ? Color(red: 0.639, green: 0.608, blue: 0.561) : OpticalTheme.sage))
                            .frame(width: 6, height: 6)

                        Text("\(deviceName) · \(platform.displayName.uppercased()) · \(subTag)")
                            .font(.system(size: 10.5, weight: .semibold))
                            .foregroundColor(OpticalTheme.inkSecondary)
                            .lineLimit(1)

                        Spacer(minLength: 6)

                        if !player.appName.isEmpty {
                            Text(player.appName)
                                .font(.system(size: 10.5, weight: .semibold))
                                .foregroundColor(player.isPlaying ? OpticalTheme.terracotta : OpticalTheme.inkMuted)
                                .lineLimit(1)
                        }
                    }
                    .padding(.bottom, 7)

                    Text(titleDisplay)
                        .font(.system(size: 19, weight: .semibold, design: .serif))
                        .foregroundColor((player.hasMedia || !player.title.isEmpty) ? OpticalTheme.inkPrimary : OpticalTheme.inkMuted)
                        .lineLimit(1)

                    Text(artistDisplay)
                        .font(.system(size: 12.5, weight: .regular))
                        .foregroundColor(OpticalTheme.inkMuted)
                        .lineLimit(1)
                        .padding(.top, 3)
                }
            }
            .padding(.bottom, 14)

            // Control 1: Warm Terracotta Vernier Tape Scrubber
            VernierDeckScrubber(
                value: min(maxDur, player.livePosition(nowMs: frameNowMs)),
                maxValue: maxDur,
                isPlaying: player.isPlaying,
                animationsActive: animationsActive,
                time: time,
                isDragging: $isDragging,
                dragValue: $dragValue,
                onCommit: { val in onCommand("seek", val, player.sourceId ?? player.effectiveSourceId) }
            )
            .padding(.bottom, 3)

            HStack {
                Text(formatSeconds(displayedPos))
                    .foregroundColor(player.isPlaying || isDragging ? OpticalTheme.terracotta : OpticalTheme.inkSecondary)
                Spacer()
                Text(player.duration > 0 ? formatSeconds(player.duration) : "--:--")
                    .foregroundColor(OpticalTheme.inkMuted)
            }
            .font(.system(size: 11.5, weight: .semibold, design: .monospaced).monospacedDigit())
            .padding(.horizontal, 2)
            .padding(.bottom, 15)

            // Controls 2, 3, 4: Physical Tactile 3D Keycaps (ZERO emojis!)
            HStack(spacing: 10) {
                Button(action: { onCommand("prev", 0, player.sourceId ?? player.effectiveSourceId) }) {
                    HStack(spacing: 6) {
                        Image(systemName: "backward.end.fill")
                            .font(.system(size: 11, weight: .semibold))
                        Text("上一章")
                            .font(.system(size: 12.5, weight: .semibold))
                    }
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .frame(maxWidth: .infinity)
                    .frame(height: 41)
                    .background(OpticalTheme.oatKeycapGradient)
                    .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).stroke(OpticalTheme.hairline, lineWidth: 1))
                    .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                }
                .buttonStyle(KeycapPressStyle())

                Button(action: { onCommand(player.isPlaying ? "pause" : "play", 0, player.sourceId ?? player.effectiveSourceId) }) {
                    HStack(spacing: 7) {
                        Image(systemName: player.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 12.5, weight: .bold))
                        Text(player.isPlaying ? "暂停" : "播放")
                            .font(.system(size: 13.5, weight: .semibold))
                    }
                    .foregroundColor(Color(red: 1.0, green: 0.992, blue: 0.973))
                    .frame(maxWidth: .infinity)
                    .frame(height: 41)
                    .background(
                        Group {
                            if player.isPlaying {
                                OpticalTheme.terracottaGradient
                            } else {
                                OpticalTheme.espressoGradient
                            }
                        }
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 14, style: .continuous)
                            .stroke(Color.white.opacity(player.isPlaying ? 0.22 : 0.12), lineWidth: 0.9)
                    )
                    .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                    .shadow(
                        color: player.isPlaying
                            ? OpticalTheme.terracotta.opacity(0.24 + breath * 0.10)
                            : Color.black.opacity(0.14),
                        radius: player.isPlaying ? CGFloat(9 + breath * 4) : 7,
                        y: 3
                    )
                }
                .buttonStyle(KeycapPressStyle(
                    cornerRadius: 14,
                    lipColor: player.isPlaying ? Color(red: 0.651, green: 0.251, blue: 0.114) : Color(red: 0.055, green: 0.047, blue: 0.043)
                ))
                .layoutPriority(1)

                Button(action: { onCommand("next", 0, player.sourceId ?? player.effectiveSourceId) }) {
                    HStack(spacing: 6) {
                        Text("下一章")
                            .font(.system(size: 12.5, weight: .semibold))
                        Image(systemName: "forward.end.fill")
                            .font(.system(size: 11, weight: .semibold))
                    }
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .frame(maxWidth: .infinity)
                    .frame(height: 41)
                    .background(OpticalTheme.oatKeycapGradient)
                    .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).stroke(OpticalTheme.hairline, lineWidth: 1))
                    .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                }
                .buttonStyle(KeycapPressStyle())
            }
            .padding(.bottom, 2)
        }
        .padding(.horizontal, 19)
        .padding(.vertical, 18)
        .background(OpticalTheme.deckGradient)
        .overlay(
            RoundedRectangle(cornerRadius: 21, style: .continuous)
                .stroke(Color.white, lineWidth: 1)
                .padding(1)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 22, style: .continuous)
                .stroke(player.isPlaying ? OpticalTheme.activeHairline : OpticalTheme.hairline, lineWidth: 1)
        )
        .clipShape(RoundedRectangle(cornerRadius: 22, style: .continuous))
        .shadow(color: Color(red: 0.165, green: 0.129, blue: 0.094).opacity(0.055), radius: 8, y: 2)
        .shadow(
            color: player.isPlaying
                ? OpticalTheme.terracotta.opacity(0.085 + breath * 0.04)
                : Color(red: 0.165, green: 0.129, blue: 0.094).opacity(0.045),
            radius: player.isPlaying ? 22 : 16,
            y: 6
        )
        .animation(.spring(response: 0.36, dampingFraction: 0.82), value: player.isPlaying)
    }
}
