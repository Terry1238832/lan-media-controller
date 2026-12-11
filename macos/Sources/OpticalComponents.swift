import Foundation
import SwiftUI

// MARK: - Architectural Porcelain + Single Optical Cobalt Tokens
enum OpticalTheme {
    static let stageBg = Color(red: 0.953, green: 0.957, blue: 0.965)        // #F3F4F6
    static let deckTop = Color.white                                         // #FFFFFF
    static let deckBottom = Color(red: 0.980, green: 0.984, blue: 0.992)     // #FAFBFD
    static let recessedWell = Color(red: 0.937, green: 0.945, blue: 0.961)   // #EFF1F5
    static let hairline = Color(red: 0.882, green: 0.898, blue: 0.925)       // #E1E5EC
    static let activeHairline = Color(red: 0.518, green: 0.729, blue: 1.0)   // #84BAFF

    static let inkPrimary = Color(red: 0.063, green: 0.075, blue: 0.094)     // #101318
    static let inkSecondary = Color(red: 0.353, green: 0.388, blue: 0.447)   // #5A6372
    static let inkMuted = Color(red: 0.557, green: 0.592, blue: 0.651)       // #8E97A6

    static let cobalt = Color(red: 0.086, green: 0.467, blue: 1.0)           // #1677FF
    static let cobaltLight = Color(red: 0.259, green: 0.647, blue: 1.0)      // #42A5FF
    static let cobaltDeep = Color(red: 0.047, green: 0.337, blue: 0.851)     // #0C56D9

    static var deckGradient: LinearGradient {
        LinearGradient(colors: [deckTop, deckBottom], startPoint: .top, endPoint: .bottom)
    }

    static var secondaryButtonGradient: LinearGradient {
        LinearGradient(
            colors: [Color(red: 0.980, green: 0.984, blue: 0.992), Color(red: 0.937, green: 0.949, blue: 0.969)],
            startPoint: .top,
            endPoint: .bottom
        )
    }

    static var obsidianGradient: LinearGradient {
        LinearGradient(
            colors: [Color(red: 0.114, green: 0.129, blue: 0.165), Color(red: 0.051, green: 0.063, blue: 0.086)],
            startPoint: .top,
            endPoint: .bottom
        )
    }

    static var cobaltGradient: LinearGradient {
        LinearGradient(colors: [cobaltLight, cobalt, cobaltDeep], startPoint: .topLeading, endPoint: .bottomTrailing)
    }
}

/// Physical spring depression feel for tactile hardware buttons
struct TactilePressStyle: ButtonStyle {
    let pressedScale: CGFloat

    init(pressedScale: CGFloat = 0.96) {
        self.pressedScale = pressedScale
    }

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed ? pressedScale : 1.0)
            .opacity(configuration.isPressed ? 0.92 : 1.0)
            .animation(.spring(response: 0.22, dampingFraction: 0.72), value: configuration.isPressed)
    }
}

/// Foreground-only 4-bar organic acoustic wave.
/// Completely static when paused or unfocused (zero frame updates).
struct AcousticWaveBars: View {
    let isPlaying: Bool
    let time: Double
    let animationsActive: Bool

    private let phases: [Double] = [0.0, 1.45, 2.85, 4.15]
    private let freqs: [Double] = [4.3, 5.7, 3.9, 5.1]

    var body: some View {
        HStack(spacing: 3.2) {
            ForEach(0..<4, id: \.self) { i in
                let h = barHeight(index: i)
                RoundedRectangle(cornerRadius: 1.4, style: .continuous)
                    .fill(isPlaying ? OpticalTheme.cobalt : Color(red: 0.796, green: 0.824, blue: 0.867))
                    .frame(width: 2.6, height: h)
            }
        }
        .frame(width: 22, height: 18, alignment: .center)
        .animation(.spring(response: 0.34, dampingFraction: 0.78), value: isPlaying)
    }

    private func barHeight(index: Int) -> CGFloat {
        guard isPlaying else { return 3.5 }
        guard animationsActive else { return index % 2 == 0 ? 11.5 : 7.5 }
        let wave = 0.5 + 0.5 * sin(time * freqs[index] + phases[index])
        let harmonic = 0.5 + 0.5 * sin(time * (freqs[index] * 0.53) + phases[index] * 1.7)
        return CGFloat(4.0 + (wave * 0.65 + harmonic * 0.35) * 12.5)
    }
}

/// Precision Machined Vernier Caliper Scrubber:
/// - 45 rhythmic precision ticks (every 5th tall, smooth cosine edge fade-out, subtle lens magnification)
/// - Recessed machined channel + cobalt active track
/// - Refractive liquid-glass lens with spring damping & 5-second seamless optical breathing in foreground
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
                        with: .color(Color(red: 0.902, green: 0.914, blue: 0.941))
                    )

                    let fillW = max(0, ratio * usable)
                    if fillW > 0.5 {
                        let fillRect = CGRect(x: pad, y: trackY - 1.75, width: fillW, height: 3.5)
                        ctx.fill(
                            Path(roundedRect: fillRect, cornerRadius: 1.75),
                            with: .linearGradient(
                                Gradient(colors: [Color(red: 0.325, green: 0.682, blue: 1.0), OpticalTheme.cobalt, OpticalTheme.cobaltDeep]),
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

                        // Smooth cosine fade-out on outer 18% edges
                        let edgeDist = min(frac, 1.0 - frac)
                        let tEdge = Double(min(1.0, max(0.0, edgeDist / 0.18)))
                        let edgeAlpha = 0.16 + 0.84 * (0.5 - 0.5 * cos(tEdge * Double.pi))

                        // Subtle optical magnification right beside glass lens
                        let distToLens = abs(frac - ratio)
                        let nearLens = max(0, 1.0 - distToLens / 0.075)

                        let tickW: CGFloat = major ? 1.5 : 1.0
                        let baseH: CGFloat = major ? 12.5 : 6.0
                        let h = baseH + nearLens * 2.5
                        let y = (major ? 2.5 : 7.5) - nearLens * 1.2
                        let rect = CGRect(x: tx - tickW * 0.5, y: y, width: tickW, height: h)

                        let col: Color
                        if passed {
                            col = major ? OpticalTheme.cobalt : Color(red: 0.510, green: 0.753, blue: 1.0)
                        } else {
                            col = major ? Color(red: 0.702, green: 0.737, blue: 0.796) : Color(red: 0.843, green: 0.863, blue: 0.898)
                        }
                        ctx.fill(
                            Path(roundedRect: rect, cornerRadius: tickW * 0.5),
                            with: .color(col.opacity(min(1.0, edgeAlpha + Double(nearLens) * 0.25)))
                        )
                    }
                }
                .allowsHitTesting(false)

                // Optical Liquid-Glass Lens Thumb
                ZStack {
                    Circle()
                        .fill(
                            LinearGradient(
                                colors: [Color.white, Color(red: 0.961, green: 0.980, blue: 1.0), Color(red: 0.863, green: 0.933, blue: 1.0)],
                                startPoint: .topLeading,
                                endPoint: .bottomTrailing
                            )
                        )
                        .overlay(
                            Circle()
                                .stroke(isPlaying || isDragging ? OpticalTheme.cobalt : Color(red: 0.549, green: 0.769, blue: 1.0), lineWidth: 1.4)
                        )
                        .shadow(color: Color.black.opacity(0.08), radius: 2, y: 1)
                        .shadow(
                            color: OpticalTheme.cobalt.opacity(isDragging ? 0.42 : (isPlaying ? 0.26 + breath * 0.14 : 0.14)),
                            radius: isDragging ? 10 : CGFloat(6 + breath * 3),
                            y: 2
                        )

                    Ellipse()
                        .fill(Color.white.opacity(0.9))
                        .frame(width: 7, height: 3.8)
                        .offset(x: -2.2, y: -4.2)

                    Circle()
                        .fill(OpticalTheme.cobalt)
                        .frame(width: 5.5, height: 5.5)
                }
                .frame(width: 19, height: 19)
                .scaleEffect(isDragging ? 1.18 : (isHovering ? 1.07 : 1.0))
                .position(x: thumbX, y: 22)
                .animation(.spring(response: 0.24, dampingFraction: 0.74), value: isDragging)
                .animation(.spring(response: 0.24, dampingFraction: 0.74), value: isHovering)
                .animation(isDragging ? nil : .spring(response: 0.38, dampingFraction: 0.86), value: ratio)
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

/// Sculpted Architectural Audio Deck Card
struct AudioDeckCard: View {
    let deviceName: String
    let platform: PlatformType
    let subTag: String
    let player: PlayerState
    let nowMs: Int64
    let animationsActive: Bool
    let onCommand: (String, Double) -> Void

    @State private var isDragging = false
    @State private var dragValue: Double = 0

    var body: some View {
        let shouldRunTimeline = animationsActive && (player.isPlaying || isDragging)

        TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: !shouldRunTimeline)) { timeline in
            let t = timeline.date.timeIntervalSinceReferenceDate
            deckBody(time: t)
        }
    }

    private func deckBody(time: Double) -> some View {
        let maxDur = max(1.0, player.duration > 0 ? player.duration : 300.0)
        let displayedPos = isDragging ? dragValue : min(maxDur, player.livePosition(nowMs: nowMs))
        let breath = (player.isPlaying && animationsActive)
            ? (0.5 + 0.5 * sin(time * (2.0 * Double.pi / 5.0)))
            : 0.0

        let titleDisplay: String = {
            if !player.hasMedia && player.title.isEmpty && player.appName.isEmpty { return "等待媒体播放" }
            return !player.title.isEmpty ? player.title : (player.isPlaying ? "正在播放" : "已暂停")
        }()

        let artistDisplay: String = {
            if !player.hasMedia && player.title.isEmpty && player.appName.isEmpty { return "播放音乐或有声书后自动同步" }
            if !player.artist.isEmpty { return player.artist }
            if !player.appName.isEmpty { return player.appName }
            return player.isPlaying ? "正在播放" : "已暂停"
        }()

        return VStack(alignment: .leading, spacing: 0) {
            // Row 1: Quiet Swiss Hardware Meta Line (NO boxed badge soup!)
            HStack(spacing: 8) {
                Circle()
                    .fill(player.isPlaying ? OpticalTheme.cobalt : (subTag == "本机" ? Color(red: 0.604, green: 0.643, blue: 0.698) : Color(red: 0.392, green: 0.659, blue: 1.0)))
                    .frame(width: 6, height: 6)

                Text("\(deviceName)  ·  \(platform.displayName.uppercased())  ·  \(subTag)")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundColor(OpticalTheme.inkSecondary)
                    .lineLimit(1)

                Spacer(minLength: 8)

                if !player.appName.isEmpty {
                    Text(player.appName)
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundColor(player.isPlaying ? Color(red: 0.078, green: 0.392, blue: 0.886) : OpticalTheme.inkMuted)
                        .lineLimit(1)
                }
            }
            .padding(.bottom, 14)

            // Row 2: Hero Track Stage + Foreground-only Organic Acoustic Wave
            HStack(alignment: .center, spacing: 12) {
                VStack(alignment: .leading, spacing: 3) {
                    Text(titleDisplay)
                        .font(.system(size: 18.5, weight: .semibold))
                        .foregroundColor((player.hasMedia || !player.title.isEmpty) ? OpticalTheme.inkPrimary : OpticalTheme.inkMuted)
                        .lineLimit(1)
                    Text(artistDisplay)
                        .font(.system(size: 12.5, weight: .regular))
                        .foregroundColor(OpticalTheme.inkMuted)
                        .lineLimit(1)
                }

                Spacer(minLength: 4)

                AcousticWaveBars(isPlaying: player.isPlaying, time: time, animationsActive: animationsActive)
            }
            .padding(.bottom, 16)

            // Control 1: Precision Damped Vernier Caliper Scrubber
            VernierDeckScrubber(
                value: min(maxDur, player.livePosition(nowMs: nowMs)),
                maxValue: maxDur,
                isPlaying: player.isPlaying,
                animationsActive: animationsActive,
                time: time,
                isDragging: $isDragging,
                dragValue: $dragValue,
                onCommit: { val in onCommand("seek", val) }
            )
            .padding(.bottom, 4)

            HStack {
                Text(formatSeconds(displayedPos))
                    .foregroundColor(player.isPlaying || isDragging ? OpticalTheme.cobalt : OpticalTheme.inkSecondary)
                Spacer()
                Text(player.duration > 0 ? formatSeconds(player.duration) : "--:--")
                    .foregroundColor(OpticalTheme.inkMuted)
            }
            .font(.system(size: 11.5, weight: .semibold, design: .monospaced).monospacedDigit())
            .padding(.horizontal, 2)
            .padding(.bottom, 16)

            // Controls 2, 3, 4: Sculpted Vector Transport Dock (ZERO emojis!)
            HStack(spacing: 10) {
                Button(action: { onCommand("prev", 0) }) {
                    HStack(spacing: 6) {
                        Image(systemName: "backward.end.fill")
                            .font(.system(size: 11, weight: .semibold))
                        Text("上一章")
                            .font(.system(size: 12.5, weight: .semibold))
                    }
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .frame(maxWidth: .infinity)
                    .frame(height: 42)
                    .background(OpticalTheme.secondaryButtonGradient)
                    .overlay(
                        RoundedRectangle(cornerRadius: 14, style: .continuous)
                            .stroke(OpticalTheme.hairline, lineWidth: 1)
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 13, style: .continuous)
                            .stroke(Color.white.opacity(0.85), lineWidth: 0.8)
                            .padding(0.8)
                    )
                    .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                }
                .buttonStyle(TactilePressStyle())

                Button(action: { onCommand("toggle", 0) }) {
                    HStack(spacing: 7) {
                        Image(systemName: player.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 12.5, weight: .bold))
                        Text(player.isPlaying ? "暂停" : "播放")
                            .font(.system(size: 13.5, weight: .semibold))
                    }
                    .foregroundColor(.white)
                    .frame(maxWidth: .infinity)
                    .frame(height: 42)
                    .background(
                        Group {
                            if player.isPlaying {
                                OpticalTheme.cobaltGradient
                            } else {
                                OpticalTheme.obsidianGradient
                            }
                        }
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 14, style: .continuous)
                            .stroke(Color.white.opacity(player.isPlaying ? 0.28 : 0.14), lineWidth: 0.9)
                    )
                    .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                    .shadow(
                        color: player.isPlaying
                            ? OpticalTheme.cobalt.opacity(0.24 + breath * 0.12)
                            : Color.black.opacity(0.14),
                        radius: player.isPlaying ? CGFloat(10 + breath * 4) : 8,
                        y: 3
                    )
                }
                .buttonStyle(TactilePressStyle(pressedScale: 0.955))
                .layoutPriority(1)

                Button(action: { onCommand("next", 0) }) {
                    HStack(spacing: 6) {
                        Text("下一章")
                            .font(.system(size: 12.5, weight: .semibold))
                        Image(systemName: "forward.end.fill")
                            .font(.system(size: 11, weight: .semibold))
                    }
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .frame(maxWidth: .infinity)
                    .frame(height: 42)
                    .background(OpticalTheme.secondaryButtonGradient)
                    .overlay(
                        RoundedRectangle(cornerRadius: 14, style: .continuous)
                            .stroke(OpticalTheme.hairline, lineWidth: 1)
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 13, style: .continuous)
                            .stroke(Color.white.opacity(0.85), lineWidth: 0.8)
                            .padding(0.8)
                    )
                    .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                }
                .buttonStyle(TactilePressStyle())
            }
        }
        .padding(.horizontal, 20)
        .padding(.vertical, 19)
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
        // Dinggao two-layer tactile shadow: crisp contact ambient + cool transmitted cobalt breathing glow
        .shadow(color: Color.black.opacity(0.05), radius: 8, y: 2)
        .shadow(
            color: player.isPlaying
                ? OpticalTheme.cobalt.opacity(0.085 + breath * 0.045)
                : Color.black.opacity(0.04),
            radius: player.isPlaying ? 22 : 16,
            y: 6
        )
        .animation(.spring(response: 0.36, dampingFraction: 0.82), value: player.isPlaying)
    }
}
