import SwiftUI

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
    @Environment(\.scenePhase) private var scenePhase

    @State private var nameInput = ""
    @State private var showPreferences = false
    @State private var manualIPInput = ""
    @State private var manualIPStatus = "直连"

    private var animationsActive: Bool {
        scenePhase == .active
    }

    var body: some View {
        Group {
            if scenePhase == .background {
                IOSOpticalTheme.stageBg.ignoresSafeArea()
            } else {
                activeConsoleView
            }
        }
        .preferredColorScheme(.light)
        .onAppear {
            nameInput = engine.deviceName
            engine.setForegroundUIActive(scenePhase == .active)
        }
        .onChange(of: scenePhase) { newPhase in
            engine.setForegroundUIActive(newPhase == .active)
        }
    }

    private var activeConsoleView: some View {
        ZStack {
            IOSOpticalTheme.stageBg.ignoresSafeArea()
            ScrollView {
                VStack(spacing: 16) {
                    consoleHeader

                    if showPreferences {
                        preferencesDrawer
                            .transition(.opacity.combined(with: .move(edge: .top)))
                    }

                    decksList
                }
                .padding(.horizontal, 18)
                .padding(.vertical, 16)
            }
        }
    }

    private var consoleHeader: some View {
        HStack(spacing: 12) {
            // Mini Turntable Emblem matching the App Icon
            ZStack {
                RoundedRectangle(cornerRadius: 11, style: .continuous)
                    .fill(Color(red: 0.980, green: 0.961, blue: 0.922))
                    .frame(width: 36, height: 36)
                    .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
                    .shadow(color: Color(red: 0.165, green: 0.129, blue: 0.094).opacity(0.07), radius: 6, y: 2)

                Circle()
                    .fill(Color(red: 0.133, green: 0.122, blue: 0.114))
                    .frame(width: 22, height: 22)
                    .offset(x: -2, y: 1)

                Circle()
                    .fill(IOSOpticalTheme.terracotta)
                    .frame(width: 10, height: 10)
                    .offset(x: -2, y: 1)

                Circle()
                    .fill(Color(red: 0.980, green: 0.961, blue: 0.922))
                    .frame(width: 3, height: 3)
                    .offset(x: -2, y: 1)

                Path { p in
                    p.move(to: CGPoint(x: 28, y: 8))
                    p.addLine(to: CGPoint(x: 27, y: 19))
                    p.addLine(to: CGPoint(x: 23.5, y: 23.5))
                }
                .stroke(Color(red: 0.780, green: 0.741, blue: 0.690), style: StrokeStyle(lineWidth: 1.7, lineCap: .round, lineJoin: .round))
                .frame(width: 36, height: 36)

                Circle()
                    .fill(IOSOpticalTheme.terracotta)
                    .frame(width: 5, height: 5)
                    .offset(x: 10, y: -10)
            }

            VStack(alignment: .leading, spacing: 2) {
                Text(engine.deviceName)
                    .font(.system(size: 16.5, weight: .semibold, design: .serif))
                    .foregroundColor(IOSOpticalTheme.inkPrimary)
                    .lineLimit(1)

                HStack(spacing: 6) {
                    Circle()
                        .fill(IOSOpticalTheme.sage)
                        .frame(width: 6, height: 6)
                    Text(engine.nearbyPeers.isEmpty
                         ? "\(engine.displayedLanName)  ·  仅本机"
                         : "\(engine.displayedLanName)  ·  \(1 + engine.nearbyPeers.count) 台在线")
                        .font(.system(size: 11.5))
                        .foregroundColor(IOSOpticalTheme.inkSecondary)
                        .lineLimit(1)
                }
            }

            Spacer(minLength: 8)

            Button(action: { engine.scanNearbyDevices() }) {
                TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: !(animationsActive && engine.isScanning))) { tl in
                    let angle = (animationsActive && engine.isScanning)
                        ? (tl.date.timeIntervalSinceReferenceDate * 300.0).truncatingRemainder(dividingBy: 360.0)
                        : 0.0
                    IOSSymmetricRefreshGlyph(color: engine.isScanning ? IOSOpticalTheme.terracotta : IOSOpticalTheme.inkPrimary)
                        .rotationEffect(.degrees(angle))
                        .frame(width: 38, height: 38)
                        .background(IOSOpticalTheme.deckTop)
                        .overlay(Circle().stroke(engine.isScanning ? IOSOpticalTheme.terracotta : IOSOpticalTheme.hairline, lineWidth: 1))
                        .clipShape(Circle())
                }
            }
            .buttonStyle(IOSKeycapPressStyle(cornerRadius: 19, lipColor: Color(red: 0.847, green: 0.808, blue: 0.741)))

            Button(action: {
                withAnimation(.spring(response: 0.34, dampingFraction: 0.82)) {
                    showPreferences.toggle()
                }
            }) {
                Image(systemName: "slider.horizontal.3")
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundColor(showPreferences ? IOSOpticalTheme.terracotta : IOSOpticalTheme.inkPrimary)
                    .frame(width: 38, height: 38)
                    .background(IOSOpticalTheme.deckTop)
                    .overlay(Circle().stroke(showPreferences ? IOSOpticalTheme.terracotta : IOSOpticalTheme.hairline, lineWidth: 1))
                    .clipShape(Circle())
            }
            .buttonStyle(IOSKeycapPressStyle(cornerRadius: 19, lipColor: Color(red: 0.847, green: 0.808, blue: 0.741)))
        }
        .padding(.horizontal, 2)
    }

    private var preferencesDrawer: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("本机名称")
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundColor(IOSOpticalTheme.inkSecondary)
                Spacer()
                Text("后台音频保活 · 后台零动画渲染")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundColor(IOSOpticalTheme.sage)
            }

            HStack(spacing: 8) {
                TextField("输入设备名称", text: $nameInput)
                    .font(.system(size: 13.5))
                    .foregroundColor(IOSOpticalTheme.inkPrimary)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 9.5)
                    .background(IOSOpticalTheme.recessedWell)
                    .cornerRadius(11)
                    .overlay(RoundedRectangle(cornerRadius: 11).stroke(IOSOpticalTheme.hairline, lineWidth: 1))

                Button(action: { engine.saveDeviceName(nameInput) }) {
                    Text("保存")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundColor(IOSOpticalTheme.inkPrimary)
                        .padding(.horizontal, 16)
                        .frame(height: 38)
                        .background(IOSOpticalTheme.oatKeycapGradient)
                        .overlay(RoundedRectangle(cornerRadius: 11).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
                        .clipShape(RoundedRectangle(cornerRadius: 11))
                }
                .buttonStyle(IOSKeycapPressStyle(cornerRadius: 11))
            }

            Rectangle().fill(Color(red: 0.918, green: 0.890, blue: 0.839)).frame(height: 1)

            Text("手动直连同局域网 IP")
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundColor(IOSOpticalTheme.inkSecondary)

            HStack(spacing: 8) {
                TextField("例如 10.0.0.206", text: $manualIPInput)
                    .keyboardType(.numbersAndPunctuation)
                    .font(.system(size: 13, design: .monospaced))
                    .foregroundColor(IOSOpticalTheme.inkPrimary)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 9.5)
                    .background(IOSOpticalTheme.recessedWell)
                    .cornerRadius(11)
                    .overlay(RoundedRectangle(cornerRadius: 11).stroke(IOSOpticalTheme.hairline, lineWidth: 1))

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
                        .frame(height: 38)
                        .background(IOSOpticalTheme.terracotta)
                        .clipShape(RoundedRectangle(cornerRadius: 11))
                }
                .buttonStyle(IOSKeycapPressStyle(cornerRadius: 11, lipColor: Color(red: 0.651, green: 0.251, blue: 0.114)))
            }
        }
        .padding(18)
        .background(IOSOpticalTheme.deckTop)
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
        .cornerRadius(18)
        .shadow(color: Color(red: 0.165, green: 0.129, blue: 0.094).opacity(0.06), radius: 14, y: 4)
    }

    private var decksList: some View {
        VStack(spacing: 15) {
            IOSAudioDeckCard(
                deviceName: engine.deviceName,
                platform: .ios,
                subTag: "本机",
                primaryPlayer: engine.localPlayer,
                sources: [],
                nowMs: engine.uiTick,
                animationsActive: animationsActive
            ) { action, pos, sourceId in
                engine.sendCommand(to: engine.deviceId, action: action, position: pos, sourceId: sourceId)
            }

            ForEach(engine.nearbyPeers) { peer in
                IOSAudioDeckCard(
                    deviceName: peer.alias,
                    platform: peer.platform,
                    subTag: peer.ip.isEmpty ? "局域网" : peer.ip,
                    primaryPlayer: peer.player,
                    sources: peer.sources,
                    nowMs: engine.uiTick,
                    animationsActive: animationsActive
                ) { action, pos, sourceId in
                    engine.sendCommand(to: peer.id, action: action, position: pos, sourceId: sourceId)
                }
            }
        }
    }
}
