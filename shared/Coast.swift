import SwiftUI
import AVFoundation

enum Seascape: Int, CaseIterable, Identifiable {
    case amber, polar, blue
    var id: Int { rawValue }
    var symbol: String {
        switch self {
        case .amber: return "sun.horizon.fill"
        case .polar: return "moon.stars.fill"
        case .blue: return "cloud.sun.fill"
        }
    }
    var file: String { ["Amber", "Polar", "Blue"][id] }
    var name: String { ["落日航线", "极光之夜", "晴空海岸"][id] }
    var artist: String { ["海浪与钢琴", "夜雨与弦乐", "微风与风铃"][id] }
    var tint: Color { [Color.peach, Color(red: 0.56, green: 0.94, blue: 0.87),
                       Color(red: 0.67, green: 0.88, blue: 1)][id] }
}

extension Color {
    static let peach = Color(red: 1, green: 0.73, blue: 0.50)
    static let night = Color(red: 0.035, green: 0.06, blue: 0.125)
    static let shell = Color(red: 1, green: 0.975, blue: 0.94)
}

@MainActor
final class IsleAudio: ObservableObject {
    private var player: AVAudioPlayer?
    @Published var failed = false
    @Published var volume: Double = 0.55 {
        didSet { player?.volume = Float(volume) }
    }
    var playing: Bool { player?.isPlaying == true }
    var position: Double { player?.currentTime ?? 0 }
    var duration: Double { player?.duration ?? 96 }

    func select(_ scene: Seascape) {
        let resume = playing
        player?.stop()
        player = nil
        guard let url = Bundle.main.url(forResource: scene.file, withExtension: "m4a", subdirectory: "Isle"),
              let loop = try? AVAudioPlayer(contentsOf: url) else { failed = true; return }
        loop.volume = Float(volume)
        loop.numberOfLoops = -1
        player = loop
        if resume { play() }
        objectWillChange.send()
    }

    func play() {
        failed = player?.play() != true
        objectWillChange.send()
    }

    func pause() {
        player?.pause()
        objectWillChange.send()
    }

    func seek(_ value: Double) {
        player?.currentTime = min(max(0, value), max(0, duration - 0.01))
        objectWillChange.send()
    }
}

struct IsleLogo: View {
    var body: some View {
        Canvas { context, _ in
            var sun = Path()
            sun.addArc(center: CGPoint(x: 18, y: 14), radius: 11, startAngle: .degrees(180), endAngle: .zero, clockwise: false)
            sun.addQuadCurve(to: CGPoint(x: 18, y: 14), control: CGPoint(x: 24, y: 17))
            sun.addQuadCurve(to: CGPoint(x: 7, y: 14), control: CGPoint(x: 12, y: 11))
            context.fill(sun, with: .color(.peach))
            for i in [CGFloat(0), 6] {
                let y = 19 + i
                var p = Path()
                p.move(to: CGPoint(x: 2 + i / 2, y: y))
                p.addCurve(to: CGPoint(x: 34 - i / 2, y: y), control1: CGPoint(x: 14, y: y - 7),
                           control2: CGPoint(x: 22, y: y + 7))
                context.stroke(p, with: .color(.shell), style: StrokeStyle(lineWidth: 2.3, lineCap: .round))
            }
        }.frame(width: 36, height: 30)
    }
}

private struct Layers {
    let sky: Image
    let land: Image
    static let sail = load("Sail")
    static func load(_ name: String, sky: Bool = false) -> Image {
        if let file = Bundle.main.url(forResource: name, withExtension: sky ? "jpg" : "png",
                                      subdirectory: sky ? "Scenes" : "Isle") {
            #if os(macOS)
            if let img = NSImage(contentsOf: file) { return Image(nsImage: img) }
            #else
            if let img = UIImage(contentsOfFile: file.path) { return Image(uiImage: img) }
            #endif
        }
        return Image(systemName: "photo")
    }

    init(_ scene: Seascape) {
        sky = Self.load(scene.file, sky: true)
        land = Self.load(scene.file)
    }
}

struct Coast: View {
    let scene: Seascape
    let ratio: Double
    let animated: Bool
    let seekable: Bool
    let focus: Bool
    let seek: (Double, Bool) -> Void
    @State private var layers: Layers?
    @GestureState private var dragging = false

    var body: some View {
        GeometryReader { proxy in
            let w = proxy.size.width
            let h = proxy.size.height
            let portrait = w < h
            let s = min(w / (portrait ? 1030 : 1350), h / 940)
            let x = w * (portrait ? 0.85 : 0.783)
            let y = h * 0.565
            let span = w * (portrait ? 0.425 : 0.455)
            let boatX = 0.115 * w + span * CGFloat(ratio)
            let boatY = y - 30 * s
            ZStack(alignment: .topLeading) {
                if let layers {
                    layers.sky.resizable()
                        .frame(width: max(w, h * 1.6), height: h)
                        .position(x: w * (portrait ? 0.38 : 0.5), y: h / 2)
                    Ellipse().fill(RadialGradient(colors: [.night.opacity(0.7), .clear], center: .center,
                                                  startRadius: 0, endRadius: 310 * s))
                        .frame(width: 620 * s, height: 620 * s).scaleEffect(x: 1, y: 0.14)
                        .position(x: x + 20 * s, y: y + 34 * s)
                    layers.land.resizable().frame(width: 800 * s, height: 480 * s)
                        .position(x: x, y: y - 160 * s)
                    TimelineView(.animation(minimumInterval: 1.0 / 24, paused: !animated)) { clock in
                        let t = animated ? clock.date.timeIntervalSinceReferenceDate : 0
                        ZStack(alignment: .topLeading) {
                            Canvas { ctx, size in
                                drawLight(&ctx, size, CGPoint(x: x, y: y - 299 * s), s, t)
                            }
                            Layers.sail.resizable().frame(width: 96 * s, height: 96 * s)
                                .rotationEffect(.degrees(2.4 * sin(t * 1.64)), anchor: .bottom)
                                .position(x: boatX, y: y - 38 * s + 2 * s * sin(t * 1.21))
                        }
                    }
                    .frame(width: w, height: h)
                    LinearGradient(stops: [
                        .init(color: .night.opacity(0.55), location: 0),
                        .init(color: .clear, location: 0.22),
                        .init(color: .clear, location: 0.49),
                        .init(color: .night.opacity(focus ? 0.08 : 0.42), location: 0.60),
                        .init(color: .night.opacity(focus ? 0.32 : 0.96), location: 0.82),
                        .init(color: .night, location: 1)
                    ], startPoint: .top, endPoint: .bottom)
                    if seekable {
                        if dragging {
                            Path { path in
                                path.move(to: CGPoint(x: w * 0.115, y: y))
                                path.addLine(to: CGPoint(x: w * 0.115 + span, y: y))
                            }.stroke(.white.opacity(0.75), style: StrokeStyle(lineWidth: 1, dash: [3, 4]))
                        }
                        Color.clear.frame(width: max(56, s * 90), height: max(52, s * 88))
                            .contentShape(Rectangle())
                            .gesture(DragGesture(minimumDistance: 2, coordinateSpace: .named("water"))
                                .updating($dragging) { _, active, _ in active = true }
                                .onChanged { seek(min(1, max(0, ($0.location.x - 0.115 * w) / max(1, span))), false) }
                                .onEnded { seek(min(1, max(0, ($0.location.x - 0.115 * w) / max(1, span))), true) })
                            .position(x: boatX, y: boatY)
                    }
                }
            }
            .frame(width: w, height: h).clipped()
            .coordinateSpace(name: "water")
            .onAppear { layers = Layers(scene) }
            .onChange(of: scene) { layers = Layers($0) }
        }
    }

    private func drawLight(_ ctx: inout GraphicsContext, _ size: CGSize, _ lamp: CGPoint, _ scale: CGFloat, _ t: Double) {
        let reach = lamp.x - size.width * 0.23
        let end = CGPoint(x: lamp.x - reach, y: lamp.y + reach * (0.07 + 0.09 * sin(t * 0.43)))
        var beam = Path()
        beam.move(to: lamp)
        beam.addLine(to: CGPoint(x: end.x, y: end.y - reach * 0.075))
        beam.addLine(to: CGPoint(x: end.x, y: end.y + reach * 0.075))
        beam.closeSubpath()
        let warm = Color(red: 1, green: 0.85, blue: 0.52)
        ctx.fill(beam, with: .linearGradient(Gradient(colors: [warm.opacity(0.48), .clear]), startPoint: lamp, endPoint: end))
        let r = 48 * scale
        ctx.fill(Path(ellipseIn: CGRect(x: lamp.x - r, y: lamp.y - r, width: 2 * r, height: 2 * r)),
                 with: .radialGradient(Gradient(colors: [.white, warm.opacity(0.34), .clear]), center: lamp, startRadius: 0, endRadius: r))
        for i in 0..<6 {
            let a = Double(i)
            let x = size.width * (0.12 + 0.032 * a + 0.016 * sin(t * 0.17))
            let y = size.height * (0.29 + 0.024 * sin(a * 2.6 + t * 0.24))
            let d = max(4, 8 * scale)
            let lift = d * (0.46 + 0.22 * sin(3 * t + a))
            var bird = Path()
            bird.move(to: CGPoint(x: x - d, y: y - lift))
            bird.addQuadCurve(to: CGPoint(x: x, y: y), control: CGPoint(x: x - d * 0.35, y: y - lift))
            bird.addQuadCurve(to: CGPoint(x: x + d, y: y - lift), control: CGPoint(x: x + d * 0.35, y: y - lift))
            ctx.stroke(bird, with: .color(.night.opacity(0.87)), lineWidth: max(1.15, 2 * scale))
        }
    }
}
