import SwiftUI
import AppKit

struct ContentView: View {
    @ObservedObject var engine: SyncEngine
    @ObservedObject var lifecycle: RenderLifecycle

    @State private var nameInput: String = ""
    @State private var showPreferences: Bool = false
    @State private var manualIPInput: String = ""
    @State private var manualIPStatus: String = "直连"

    var body: some View {
        Group {
            if lifecycle.tier == .suspendedHidden {
                OpticalTheme.stageBg.ignoresSafeArea()
            } else {
                activeConsoleView
            }
        }
        .preferredColorScheme(.light)
        .frame(minWidth: 460, idealWidth: 530, minHeight: 540, idealHeight: 700)
        .onAppear {
            nameInput = engine.deviceName
            lifecycle.evaluate(delayed: false)
        }
    }

    private var animationsActive: Bool {
        lifecycle.tier == .foregroundActive
    }

    private var activeConsoleView: some View {
        ZStack {
            OpticalTheme.stageBg.ignoresSafeArea()
            ScrollView {
                VStack(spacing: 16) {
                    consoleHeader

                    if showPreferences {
                        preferencesDrawer
                            .transition(.opacity.combined(with: .move(edge: .top)))
                    }

                    decksList
                }
                .padding(.horizontal, 22)
                .padding(.vertical, 18)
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
                    .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(OpticalTheme.hairline, lineWidth: 1))
                    .shadow(color: Color(red: 0.165, green: 0.129, blue: 0.094).opacity(0.07), radius: 6, y: 2)

                Circle()
                    .fill(Color(red: 0.133, green: 0.122, blue: 0.114))
                    .frame(width: 22, height: 22)
                    .offset(x: -2, y: 1)

                Circle()
                    .fill(OpticalTheme.terracotta)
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
                    .fill(OpticalTheme.terracotta)
                    .frame(width: 5, height: 5)
                    .offset(x: 10, y: -10)
            }

            VStack(alignment: .leading, spacing: 2) {
                Text(engine.deviceName)
                    .font(.system(size: 16, weight: .semibold, design: .serif))
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .lineLimit(1)

                HStack(spacing: 6) {
                    Circle()
                        .fill(OpticalTheme.sage)
                        .frame(width: 6, height: 6)
                    Text(engine.nearbyPeers.isEmpty
                         ? "\(engine.displayedLanName)  ·  仅本机"
                         : "\(engine.displayedLanName)  ·  \(1 + engine.nearbyPeers.count) 台在线")
                        .font(.system(size: 11.5))
                        .foregroundColor(OpticalTheme.inkSecondary)
                        .lineLimit(1)
                }
            }

            Spacer(minLength: 8)

            // Mathematically dead-center symmetric Refresh Keycap
            Button(action: { engine.scanNearbyDevices() }) {
                TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: !(animationsActive && engine.isScanning))) { tl in
                    let angle = (animationsActive && engine.isScanning)
                        ? (tl.date.timeIntervalSinceReferenceDate * 300.0).truncatingRemainder(dividingBy: 360.0)
                        : 0.0
                    SymmetricRefreshGlyph(color: engine.isScanning ? OpticalTheme.terracotta : OpticalTheme.inkPrimary)
                        .rotationEffect(.degrees(angle))
                        .frame(width: 38, height: 38)
                        .background(OpticalTheme.deckTop)
                        .overlay(Circle().stroke(engine.isScanning ? OpticalTheme.terracotta : OpticalTheme.hairline, lineWidth: 1))
                        .clipShape(Circle())
                }
            }
            .buttonStyle(KeycapPressStyle(cornerRadius: 19, lipColor: Color(red: 0.847, green: 0.808, blue: 0.741)))
            .help("扫描附近局域网设备")

            // Centered Sliders Drawer Keycap
            Button(action: {
                withAnimation(.spring(response: 0.34, dampingFraction: 0.82)) {
                    showPreferences.toggle()
                }
            }) {
                Image(systemName: "slider.horizontal.3")
                    .font(.system(size: 13.5, weight: .semibold))
                    .foregroundColor(showPreferences ? OpticalTheme.terracotta : OpticalTheme.inkPrimary)
                    .frame(width: 38, height: 38)
                    .background(OpticalTheme.deckTop)
                    .overlay(Circle().stroke(showPreferences ? OpticalTheme.terracotta : OpticalTheme.hairline, lineWidth: 1))
                    .clipShape(Circle())
            }
            .buttonStyle(KeycapPressStyle(cornerRadius: 19, lipColor: Color(red: 0.847, green: 0.808, blue: 0.741)))
            .help("设备名称、开机自启与手动 IP")
        }
        .padding(.horizontal, 2)
    }

    private var preferencesDrawer: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("本机名称")
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundColor(OpticalTheme.inkSecondary)

            HStack(spacing: 8) {
                TextField("输入设备名称（如：书房 MacBook）", text: $nameInput)
                    .textFieldStyle(.plain)
                    .font(.system(size: 13))
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .padding(.horizontal, 11)
                    .padding(.vertical, 8.5)
                    .background(OpticalTheme.recessedWell)
                    .cornerRadius(11)
                    .overlay(RoundedRectangle(cornerRadius: 11).stroke(OpticalTheme.hairline, lineWidth: 1))
                    .onSubmit { engine.saveDeviceName(nameInput) }

                Button(action: { engine.saveDeviceName(nameInput) }) {
                    Text("保存")
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundColor(OpticalTheme.inkPrimary)
                        .padding(.horizontal, 15)
                        .frame(height: 35)
                        .background(OpticalTheme.oatKeycapGradient)
                        .overlay(RoundedRectangle(cornerRadius: 11).stroke(OpticalTheme.hairline, lineWidth: 1))
                        .clipShape(RoundedRectangle(cornerRadius: 11))
                }
                .buttonStyle(KeycapPressStyle(cornerRadius: 11))
            }

            Rectangle().fill(Color(red: 0.918, green: 0.890, blue: 0.839)).frame(height: 1)

            HStack {
                Text("开机静默自启（隐入顶部菜单栏，零动画占用）")
                    .font(.system(size: 12.5, weight: .medium))
                    .foregroundColor(OpticalTheme.inkSecondary)
                Spacer()
                Toggle("", isOn: Binding(
                    get: { engine.autoStartEnabled },
                    set: { engine.setAutoStart($0) }
                ))
                .labelsHidden()
                .toggleStyle(.switch)
                .tint(OpticalTheme.terracotta)
                .controlSize(.small)
            }

            Rectangle().fill(Color(red: 0.918, green: 0.890, blue: 0.839)).frame(height: 1)

            Text("手动直连同局域网 IP")
                .font(.system(size: 11.5, weight: .semibold))
                .foregroundColor(OpticalTheme.inkSecondary)

            HStack(spacing: 8) {
                TextField("例如 10.0.0.149", text: $manualIPInput)
                    .textFieldStyle(.plain)
                    .font(.system(size: 12.5, design: .monospaced))
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .padding(.horizontal, 11)
                    .padding(.vertical, 8.5)
                    .background(OpticalTheme.recessedWell)
                    .cornerRadius(11)
                    .overlay(RoundedRectangle(cornerRadius: 11).stroke(OpticalTheme.hairline, lineWidth: 1))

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
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundColor(.white)
                        .padding(.horizontal, 16)
                        .frame(height: 35)
                        .background(OpticalTheme.terracotta)
                        .clipShape(RoundedRectangle(cornerRadius: 11))
                }
                .buttonStyle(KeycapPressStyle(cornerRadius: 11, lipColor: Color(red: 0.651, green: 0.251, blue: 0.114)))
            }
        }
        .padding(18)
        .background(OpticalTheme.deckTop)
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(OpticalTheme.hairline, lineWidth: 1))
        .cornerRadius(18)
        .shadow(color: Color(red: 0.165, green: 0.129, blue: 0.094).opacity(0.06), radius: 14, y: 4)
    }

    private var decksList: some View {
        VStack(spacing: 15) {
            AudioDeckCard(
                deviceName: engine.deviceName,
                platform: .macos,
                subTag: "本机",
                primaryPlayer: engine.localPlayer,
                sources: engine.localSources,
                nowMs: engine.uiTick,
                animationsActive: animationsActive,
                onCommand: { action, pos, sourceId in
                    engine.sendCommand(to: engine.deviceId, action: action, position: pos, sourceId: sourceId)
                }
            )

            ForEach(engine.nearbyPeers) { peer in
                AudioDeckCard(
                    deviceName: peer.alias,
                    platform: peer.platform,
                    subTag: peer.ip.isEmpty ? "局域网" : peer.ip,
                    primaryPlayer: peer.player,
                    sources: peer.sources,
                    nowMs: engine.uiTick,
                    animationsActive: animationsActive,
                    onCommand: { action, pos, sourceId in
                        engine.sendCommand(to: peer.id, action: action, position: pos, sourceId: sourceId)
                    }
                )
            }
        }
    }
}
