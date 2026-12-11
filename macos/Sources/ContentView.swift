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
                // Background / minimized / menu bar mode: completely unmount console hierarchy & animations
                OpticalTheme.stageBg
                    .ignoresSafeArea()
            } else {
                activeConsoleView
            }
        }
        .preferredColorScheme(.light)
        .frame(minWidth: 460, idealWidth: 520, minHeight: 540, idealHeight: 700)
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

    // MARK: - Slim Architectural Console Header (NO bloated top form card!)
    private var consoleHeader: some View {
        HStack(spacing: 11) {
            // Mini Sculpted Porcelain Dial Mark
            ZStack {
                Circle()
                    .fill(Color.white)
                    .frame(width: 32, height: 32)
                    .overlay(Circle().stroke(OpticalTheme.hairline, lineWidth: 1))
                    .shadow(color: Color.black.opacity(0.055), radius: 5, y: 2)

                Circle()
                    .stroke(Color(red: 0.882, green: 0.902, blue: 0.941), lineWidth: 0.9)
                    .frame(width: 22, height: 22)

                Circle()
                    .fill(OpticalTheme.cobaltGradient)
                    .frame(width: 13, height: 13)

                Image(systemName: "play.fill")
                    .font(.system(size: 5.5, weight: .bold))
                    .foregroundColor(.white)
                    .offset(x: 0.6)
            }

            VStack(alignment: .leading, spacing: 2) {
                Text(engine.deviceName)
                    .font(.system(size: 15, weight: .semibold))
                    .foregroundColor(OpticalTheme.inkPrimary)
                    .lineLimit(1)

                HStack(spacing: 6) {
                    Circle()
                        .fill(OpticalTheme.cobalt)
                        .frame(width: 5.5, height: 5.5)
                    Text(engine.nearbyPeers.isEmpty
                         ? "\(engine.displayedLanName)  ·  仅本机"
                         : "\(engine.displayedLanName)  ·  \(1 + engine.nearbyPeers.count) 台在线")
                        .font(.system(size: 11.5, weight: .regular))
                        .foregroundColor(OpticalTheme.inkSecondary)
                        .lineLimit(1)
                }
            }

            Spacer(minLength: 8)

            // Circular Radar Scan Actuator (rotates ONLY while scanning in ForegroundActive)
            Button(action: { engine.scanNearbyDevices() }) {
                TimelineView(.animation(minimumInterval: 1.0 / 60.0, paused: !(animationsActive && engine.isScanning))) { tl in
                    let angle = (animationsActive && engine.isScanning)
                        ? (tl.date.timeIntervalSinceReferenceDate * 320.0).truncatingRemainder(dividingBy: 360.0)
                        : 0.0
                    Image(systemName: "arrow.clockwise")
                        .font(.system(size: 13.5, weight: .semibold))
                        .foregroundColor(engine.isScanning ? OpticalTheme.cobalt : OpticalTheme.inkPrimary)
                        .rotationEffect(.degrees(angle))
                        .frame(width: 36, height: 36)
                        .background(Color.white)
                        .overlay(Circle().stroke(engine.isScanning ? OpticalTheme.cobalt : OpticalTheme.hairline, lineWidth: 1))
                        .clipShape(Circle())
                        .shadow(color: Color.black.opacity(0.045), radius: 6, y: 2)
                }
            }
            .buttonStyle(TactilePressStyle(pressedScale: 0.92))
            .help("扫描附近局域网设备")

            // Circular Preferences Drawer Toggle
            Button(action: {
                withAnimation(.spring(response: 0.34, dampingFraction: 0.82)) {
                    showPreferences.toggle()
                }
            }) {
                Image(systemName: "slider.horizontal.3")
                    .font(.system(size: 13.5, weight: .semibold))
                    .foregroundColor(showPreferences ? OpticalTheme.cobalt : OpticalTheme.inkPrimary)
                    .frame(width: 36, height: 36)
                    .background(Color.white)
                    .overlay(Circle().stroke(showPreferences ? OpticalTheme.cobalt : OpticalTheme.hairline, lineWidth: 1))
                    .clipShape(Circle())
                    .shadow(color: Color.black.opacity(0.045), radius: 6, y: 2)
            }
            .buttonStyle(TactilePressStyle(pressedScale: 0.92))
            .help("设备名称、开机自启与手动 IP")
        }
        .padding(.horizontal, 2)
    }

    // MARK: - Collapsible Preferences Drawer (Hidden by default)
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
                        .background(OpticalTheme.secondaryButtonGradient)
                        .overlay(RoundedRectangle(cornerRadius: 11).stroke(OpticalTheme.hairline, lineWidth: 1))
                        .cornerRadius(11)
                }
                .buttonStyle(TactilePressStyle())
            }

            Rectangle().fill(Color(red: 0.933, green: 0.941, blue: 0.961)).frame(height: 1)

            HStack {
                Text("开机静默自启（驻留顶部菜单栏，零动画占用）")
                    .font(.system(size: 12.5, weight: .medium))
                    .foregroundColor(OpticalTheme.inkSecondary)
                Spacer()
                Toggle("", isOn: Binding(
                    get: { engine.autoStartEnabled },
                    set: { engine.setAutoStart($0) }
                ))
                .labelsHidden()
                .toggleStyle(.switch)
                .tint(OpticalTheme.cobalt)
                .controlSize(.small)
            }

            Rectangle().fill(Color(red: 0.933, green: 0.941, blue: 0.961)).frame(height: 1)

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
                        .background(OpticalTheme.cobalt)
                        .cornerRadius(11)
                }
                .buttonStyle(TactilePressStyle())
            }
        }
        .padding(18)
        .background(Color.white)
        .overlay(RoundedRectangle(cornerRadius: 18).stroke(OpticalTheme.hairline, lineWidth: 1))
        .cornerRadius(18)
        .shadow(color: Color.black.opacity(0.05), radius: 14, y: 4)
    }

    // MARK: - Sculpted Audio Decks
    private var decksList: some View {
        VStack(spacing: 14) {
            AudioDeckCard(
                deviceName: engine.deviceName,
                platform: .macos,
                subTag: "本机",
                player: engine.localPlayer,
                nowMs: engine.uiTick,
                animationsActive: animationsActive,
                onCommand: { action, pos in
                    engine.sendCommand(to: engine.deviceId, action: action, position: pos)
                }
            )

            ForEach(engine.nearbyPeers) { peer in
                AudioDeckCard(
                    deviceName: peer.alias,
                    platform: peer.platform,
                    subTag: peer.ip.isEmpty ? "局域网" : peer.ip,
                    player: peer.player,
                    nowMs: engine.uiTick,
                    animationsActive: animationsActive,
                    onCommand: { action, pos in
                        engine.sendCommand(to: peer.id, action: action, position: pos)
                    }
                )
            }
        }
    }
}
