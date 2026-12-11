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
                // Backgrounded on iOS: completely unmount visual console & 60fps Canvas views (0 GPU load)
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

    // MARK: - Slim Architectural Console Header
    private var consoleHeader: some View {
        HStack(spacing: 11) {
            ZStack {
                Circle()
                    .fill(Color.white)
                    .frame(width: 34, height: 34)
                    .overlay(Circle().stroke(IOSOpticalTheme.hairline, lineWidth: 1))
                    .shadow(color: Color.black.opacity(0.055), radius: 5, y: 2)

                Circle()
                    .stroke(Color(red: 0.882, green: 0.902, blue: 0.941), lineWidth: 0.9)
                    .frame(width: 23, height: 23)

                Circle()
                    .fill(IOSOpticalTheme.cobaltGradient)
                    .frame(width: 14, height: 14)

                Image(systemName: "play.fill")
                    .font(.system(size: 6, weight: .bold))
                    .foregroundColor(.white)
                    .offset(x: 0.6)
            }

            VStack(alignment: .leading, spacing: 2) {
                Text(engine.deviceName)
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundColor(IOSOpticalTheme.inkPrimary)
                    .lineLimit(1)

                HStack(spacing: 6) {
                    Circle()
                        .fill(IOSOpticalTheme.cobalt)
                        .frame(width: 5.5, height: 5.5)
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
                        ? (tl.date.timeIntervalSinceReferenceDate * 320.0).truncatingRemainder(dividingBy: 360.0)
                        : 0.0
                    Image(systemName: "arrow.clockwise")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundColor(engine.isScanning ? IOSOpticalTheme.cobalt : IOSOpticalTheme.inkPrimary)
                        .rotationEffect(.degrees(angle))
                        .frame(width: 38, height: 38)
                        .background(Color.white)
                        .overlay(Circle().stroke(engine.isScanning ? IOSOpticalTheme.cobalt : IOSOpticalTheme.hairline, lineWidth: 1))
                        .clipShape(Circle())
                        .shadow(color: Color.black.opacity(0.045), radius: 6, y: 2)
                }
            }
            .buttonStyle(IOSTactilePressStyle(pressedScale: 0.92))

            Button(action: {
                withAnimation(.spring(response: 0.34, dampingFraction: 0.82)) {
                    showPreferences.toggle()
                }
            }) {
                Image(systemName: "slider.horizontal.3")
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundColor(showPreferences ? IOSOpticalTheme.cobalt : IOSOpticalTheme.inkPrimary)
                    .frame(width: 38, height: 38)
                    .background(Color.white)
                    .overlay(Circle().stroke(showPreferences ? IOSOpticalTheme.cobalt : IOSOpticalTheme.hairline, lineWidth: 1))
                    .clipShape(Circle())
                    .shadow(color: Color.black.opacity(0.045), radius: 6, y: 2)
            }
            .buttonStyle(IOSTactilePressStyle(pressedScale: 0.92))
        }
        .padding(.horizontal, 2)
    }

    // MARK: - Collapsible Preferences Drawer
    private var preferencesDrawer: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("本机名称")
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundColor(IOSOpticalTheme.inkSecondary)
                Spacer()
                Text("后台音频保活已开启 · 后台零动画渲染")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundColor(IOSOpticalTheme.cobalt)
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
                        .background(IOSOpticalTheme.secondaryButtonGradient)
                        .overlay(RoundedRectangle(cornerRadius: 11).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
                        .cornerRadius(11)
                }
                .buttonStyle(IOSTactilePressStyle())
            }

            Rectangle().fill(Color(red: 0.933, green: 0.941, blue: 0.961)).frame(height: 1)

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
                        .background(IOSOpticalTheme.cobalt)
                        .cornerRadius(11)
                }
                .buttonStyle(IOSTactilePressStyle())
            }
        }
        .padding(18)
        .background(Color.white)
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(IOSOpticalTheme.hairline, lineWidth: 1))
        .cornerRadius(18)
        .shadow(color: Color.black.opacity(0.05), radius: 14, y: 4)
    }

    // MARK: - Sculpted Audio Decks
    private var decksList: some View {
        VStack(spacing: 14) {
            IOSAudioDeckCard(
                deviceName: engine.deviceName,
                platform: .ios,
                subTag: "本机",
                player: engine.localPlayer,
                nowMs: engine.uiTick,
                animationsActive: animationsActive
            ) { action, pos in
                engine.sendCommand(to: engine.deviceId, action: action, position: pos)
            }

            ForEach(engine.nearbyPeers) { peer in
                IOSAudioDeckCard(
                    deviceName: peer.alias,
                    platform: peer.platform,
                    subTag: peer.ip.isEmpty ? "局域网" : peer.ip,
                    player: peer.player,
                    nowMs: engine.uiTick,
                    animationsActive: animationsActive
                ) { action, pos in
                    engine.sendCommand(to: peer.id, action: action, position: pos)
                }
            }
        }
    }
}
