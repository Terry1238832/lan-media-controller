import SwiftUI
import UniformTypeIdentifiers
#if os(macOS)
import AppKit
#else
import UIKit
#endif

// MARK: - Shared Apple Control Hub Design Tokens & Exact-Hit Controls

enum HubPalette {
    static let bgDeep = Color(red: 10 / 255, green: 17 / 255, blue: 32 / 255)
    static let bgSurface = Color(red: 17 / 255, green: 27 / 255, blue: 47 / 255)
    static let bgCard = Color(red: 24 / 255, green: 37 / 255, blue: 62 / 255)
    static let hairline = Color.white.opacity(0.16)
    static let amber = Color(red: 233 / 255, green: 152 / 255, blue: 83 / 255)
    static let amberSoft = Color(red: 233 / 255, green: 152 / 255, blue: 83 / 255).opacity(0.18)
    static let sage = Color(red: 143 / 255, green: 207 / 255, blue: 179 / 255)
    static let danger = Color(red: 240 / 255, green: 106 / 255, blue: 106 / 255)
    static let dangerSoft = Color(red: 240 / 255, green: 106 / 255, blue: 106 / 255).opacity(0.16)
    static let inkPrimary = Color(red: 248 / 255, green: 250 / 255, blue: 255 / 255)
    static let inkSecondary = Color(red: 176 / 255, green: 193 / 255, blue: 219 / 255)
    static let inkMuted = Color(red: 132 / 255, green: 152 / 255, blue: 182 / 255)
}

/// Ensures the interactive hit shape equals the visible rounded silhouette pixel-for-pixel.
struct HubExactButtonStyle: ButtonStyle {
    var fill: Color = HubPalette.bgCard
    var border: Color = HubPalette.hairline
    var cornerRadius: CGFloat = 13

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .background(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .fill(configuration.isPressed ? fill.opacity(0.72) : fill)
                    .overlay(
                        RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                            .fill(Color.white.opacity(configuration.isPressed ? 0.12 : 0))
                    )
            )
            .overlay(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .stroke(border, lineWidth: 1)
            )
            .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
            .contentShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
            .scaleEffect(configuration.isPressed ? 0.985 : 1.0)
            .animation(.easeOut(duration: 0.1), value: configuration.isPressed)
    }
}

/// Tactile click-or-drag anywhere slider with generous 38pt hit height and zero snapback while dragging.
struct HubTactileSlider: View {
    let value: Double
    let tint: Color
    let onChanged: (Double, Bool) -> Void

    @State private var dragging = false
    @State private var dragVal: Double = 0

    var body: some View {
        let shown = dragging ? dragVal : max(0, min(1, value))
        GeometryReader { geo in
            let w = max(1, geo.size.width)
            let pad: CGFloat = 10
            let usable = max(1, w - pad * 2)
            let fillW = CGFloat(shown) * usable

            ZStack(alignment: .leading) {
                Capsule()
                    .fill(Color.white.opacity(0.20))
                    .frame(height: 6)
                    .padding(.horizontal, pad)

                Capsule()
                    .fill(tint)
                    .frame(width: max(0, fillW), height: 6)
                    .padding(.leading, pad)

                Circle()
                    .fill(HubPalette.inkPrimary)
                    .overlay(Circle().stroke(tint, lineWidth: 2.5))
                    .frame(width: dragging ? 22 : 19, height: dragging ? 22 : 19)
                    .offset(x: pad + fillW - (dragging ? 11 : 9.5))
                    .animation(.easeOut(duration: 0.1), value: dragging)
            }
            .frame(height: 38)
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { g in
                        let v = max(0, min(1, Double((g.location.x - pad) / usable)))
                        dragging = true
                        dragVal = v
                        onChanged(v, false)
                    }
                    .onEnded { g in
                        let v = max(0, min(1, Double((g.location.x - pad) / usable)))
                        dragVal = v
                        dragging = false
                        onChanged(v, true)
                    }
            )
        }
        .frame(height: 38)
    }
}

private struct HubEndpoint: Identifiable {
    let id: String
    let name: String
    let platform: String
    let isMobile: Bool
    let isLocal: Bool
    let address: String
    let primary: Track
    let others: [Track]
}

private enum HubConfirmAction {
    case power(String)
    case killProcess(ProcessItem)
}

// MARK: - Full Cross-Platform Control Hub Sheet (macOS & iOS)

struct ControlHubSheet: View {
    @ObservedObject var engine: IsleEngine
    let initialDeviceId: String
    @Environment(\.dismiss) private var dismiss

    @State private var targetId = ""
    @State private var activeTab = "audio"
    @State private var audioSnap: AudioSnapshot?
    @State private var displaySnap: DisplayPowerSnapshot?
    @State private var processSnap: ProcessSnapshot?
    @State private var toolsSnap: ToolsSnapshot?
    @State private var lastProcessRev: Int64 = 0
    @State private var procSort = "cpu"
    @State private var procQuery = ""
    @State private var procAppsOnly = false
    @State private var showLaunchDrawer = false
    @State private var clipDraft = ""
    @State private var urlDraft = ""
    @State private var sendingFile = false
    @State private var showFileImporter = false
    @StateObject private var screenClient = ScreenStreamClient()
    @State private var screenPresetIdx = 1
    @State private var screenDisplayIdx = 0
    @State private var screenTextDraft = ""
    #if os(iOS)
    @State private var trackpadMode = true
    #endif
    @State private var cursorNormX: Double = 0.5
    @State private var cursorNormY: Double = 0.5
    @State private var loading = true
    @State private var toastText = ""
    @State private var lastSentMs: Int64 = 0
    @State private var lockSliderUntilMs: Int64 = 0
    @State private var confirmAction: HubConfirmAction? = nil
    @State private var pollTask: Task<Void, Never>? = nil
    @State private var countdownTask: Task<Void, Never>? = nil
    @State private var searchTask: Task<Void, Never>? = nil

    private var endpoints: [HubEndpoint] {
        #if os(iOS)
        let localSources: [Track] = []
        let localPlatform = "本机 · iOS"
        let localMobile = true
        #else
        let localSources = engine.localSources
        let localPlatform = "本机 · macOS"
        let localMobile = false
        #endif
        let me = HubEndpoint(
            id: engine.deviceId, name: engine.deviceName, platform: localPlatform,
            isMobile: localMobile, isLocal: true, address: "本机",
            primary: engine.localPlayer, others: localSources
        )
        let peers = engine.nearbyPeers.map {
            HubEndpoint(
                id: $0.id, name: $0.alias, platform: $0.platform.displayName,
                isMobile: $0.platform == .ios || $0.platform == .android,
                isLocal: false, address: $0.ip, primary: $0.player, others: $0.sources
            )
        }
        return [me] + peers
    }

    private var activeEndpoint: HubEndpoint {
        endpoints.first { $0.id == targetId } ?? endpoints[0]
    }

    var body: some View {
        VStack(spacing: 0) {
            headerBar
            deviceBar
            tabBar
            Divider().background(HubPalette.hairline)

            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    if !toastText.isEmpty {
                        HStack(spacing: 8) {
                            Image(systemName: "checkmark.circle.fill").foregroundStyle(HubPalette.sage)
                            Text(toastText).font(.footnote.weight(.medium)).foregroundStyle(HubPalette.inkPrimary)
                            Spacer()
                        }
                        .padding(.horizontal, 14).padding(.vertical, 10)
                        .background(HubPalette.bgCard, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                        .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).stroke(HubPalette.sage.opacity(0.45)))
                    }

                    if loading && ((activeTab == "audio" && audioSnap == nil) || (activeTab == "processes" && processSnap == nil) || (activeTab == "display" && displaySnap == nil) || (activeTab == "tools" && toolsSnap == nil)) {
                        HStack(spacing: 10) {
                            ProgressView()
                            Text("正在按需读取目标设备状态…").font(.subheadline).foregroundStyle(HubPalette.inkSecondary)
                        }
                        .padding(.vertical, 28)
                    } else if activeTab == "audio" {
                        audioSection(audioSnap ?? AudioSnapshot(ok: false, error: "暂无音频状态", supported: false))
                    } else if activeTab == "processes" {
                        processesSection(processSnap ?? ProcessSnapshot(ok: false, error: "暂无进程监控状态", supported: false))
                    } else if activeTab == "screen" {
                        screenSection()
                    } else if activeTab == "tools" {
                        toolsSection(toolsSnap ?? ToolsSnapshot(ok: false, error: "暂无效率工具状态", supported: false))
                    } else {
                        displaySection(displaySnap ?? DisplayPowerSnapshot(ok: false, error: "暂无屏幕与电源状态", supported: false))
                    }
                }
                .padding(18)
            }
        }
        .background(HubPalette.bgSurface.ignoresSafeArea())
        .foregroundStyle(HubPalette.inkPrimary)
        .preferredColorScheme(.dark)
        #if os(macOS)
        .frame(minWidth: 680, idealWidth: 780, minHeight: 540, idealHeight: 620)
        #endif
        .onAppear {
            #if os(iOS)
            // On iOS, default to the first desktop peer when available since iOS itself is a remote controller.
            if !initialDeviceId.isEmpty && initialDeviceId != engine.deviceId {
                targetId = initialDeviceId
            } else if let desk = endpoints.first(where: { !$0.isLocal && !$0.isMobile }) {
                targetId = desk.id
            } else {
                targetId = initialDeviceId.isEmpty ? engine.deviceId : initialDeviceId
            }
            #else
            targetId = initialDeviceId.isEmpty ? engine.deviceId : initialDeviceId
            #endif
            startLeaseLoop()
        }
        .onChange(of: initialDeviceId) { newId in
            if !newId.isEmpty && newId != targetId {
                switchTarget(newId)
            }
        }
        .onChange(of: screenClient.hostStatus) { st in
            if let st, st.ok {
                screenDisplayIdx = st.activeDisplayIndex
            }
        }
        .onChange(of: displaySnap?.pendingPowerRemainingSec ?? 0) { rem in
            syncCountdownTimer(remainingSec: rem)
        }
        .onDisappear {
            pollTask?.cancel()
            pollTask = nil
            countdownTask?.cancel()
            countdownTask = nil
            searchTask?.cancel()
            searchTask = nil
            screenClient.disconnect(clearError: true)
            let released = targetId
            Task { await engine.releaseLease(targetDeviceId: released) }
        }
        .fileImporter(isPresented: $showFileImporter, allowedContentTypes: [.item]) { result in
            if case .success(let url) = result {
                sendSelectedFile(url)
            }
        }
        .alert(
            confirmDialogTitle,
            isPresented: Binding(get: { confirmAction != nil }, set: { if !$0 { confirmAction = nil } })
        ) {
            Button("取消", role: .cancel) { confirmAction = nil }
            Button("确认执行", role: .destructive) {
                if let act = confirmAction {
                    confirmAction = nil
                    switch act {
                    case .power(let p):
                        triggerPower(p)
                    case .killProcess(let proc):
                        runProcessAction(ProcessActionRequest(action: "kill", pid: proc.pid), okToast: "已强制结束「\(proc.name)」")
                    }
                }
            }
        } message: {
            Text(confirmDialogMessage)
        }
    }

    private var confirmDialogTitle: String {
        switch confirmAction {
        case .power("sleep"): return "确认让目标电脑进入睡眠？"
        case .power("restart"): return "确认重启目标电脑？"
        case .power("shutdown"): return "确认关闭目标电脑？"
        case .killProcess(let proc): return "确认强制结束「\(proc.name)」？"
        default: return "确认执行高危操作？"
        }
    }

    private var confirmDialogMessage: String {
        switch confirmAction {
        case .power("sleep"): return "目标电脑将进入低功耗睡眠状态，可随时按键唤醒。"
        case .power("restart"): return "将先进入 5 秒倒计时，倒计时结束前点击顶部红色横幅可随时取消。"
        case .power("shutdown"): return "将先进入 5 秒倒计时，关机后无法再通过局域网唤醒，倒计时期间可随时取消。"
        case .killProcess(let proc): return "进程 PID：\(proc.pid)。强杀会立即终止该程序，未保存的数据将会丢失；如仅需正常退出，请优先使用「关闭」。"
        default: return ""
        }
    }

    private var headerBar: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 3) {
                Text("聚合中控台").font(.title3.bold())
                Text("当前目标：\(activeEndpoint.name)（\(activeEndpoint.platform)） · 关闭自动释放采集")
                    .font(.caption).foregroundStyle(HubPalette.inkSecondary).lineLimit(1)
            }
            Spacer(minLength: 8)
            Button {
                Task { await refreshOnce(renew: true) }
            } label: {
                Label("刷新", systemImage: "arrow.clockwise")
                    .font(.subheadline.weight(.semibold))
                    .padding(.horizontal, 12).frame(minHeight: 40)
            }
            .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgCard, cornerRadius: 11))
            .help("立即刷新目标设备状态")

            Button { dismiss() } label: {
                Label("关闭", systemImage: "xmark")
                    .font(.subheadline.weight(.semibold))
                    .padding(.horizontal, 12).frame(minHeight: 40)
            }
            .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgCard, cornerRadius: 11))
            .help("关闭中控台并返回声屿")
        }
        .padding(.horizontal, 18).padding(.top, 16).padding(.bottom, 12)
    }

    private var deviceBar: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                ForEach(endpoints) { ep in
                    let selected = ep.id == activeEndpoint.id
                    Button {
                        switchTarget(ep.id)
                    } label: {
                        HStack(spacing: 7) {
                            Image(systemName: ep.isMobile ? "iphone" : "desktopcomputer")
                                .foregroundStyle(selected ? HubPalette.amber : HubPalette.inkSecondary)
                            Text("\(ep.name) · \(ep.isLocal ? "本机" : ep.platform)")
                                .font(.subheadline.weight(selected ? .semibold : .regular))
                                .foregroundStyle(selected ? HubPalette.inkPrimary : HubPalette.inkSecondary)
                                .lineLimit(1)
                        }
                        .padding(.horizontal, 14).frame(minHeight: 42)
                    }
                    .buttonStyle(HubExactButtonStyle(
                        fill: selected ? HubPalette.amberSoft : HubPalette.bgCard,
                        border: selected ? HubPalette.amber : HubPalette.hairline,
                        cornerRadius: 12
                    ))
                }
            }
            .padding(.horizontal, 18).padding(.bottom, 12)
        }
    }

    private var tabBar: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                tabButton(id: "audio", icon: "speaker.wave.3.fill", title: "音频与混音", tip: "主音量、静音、输出设备切换与分应用音量")
                tabButton(id: "processes", icon: "cpu", title: "任务管理", tip: "CPU/内存/网络/磁盘实时监控、进程操控与启动应用")
                tabButton(id: "display", icon: "display", title: "屏幕与电源", tip: "显示器亮度、息屏唤醒、防休眠、锁屏与电源")
                tabButton(id: "screen", icon: "rectangle.on.rectangle.angled", title: "远程桌面", tip: "按需 TCP 53319 实时看屏与键鼠操控，静止自动节能")
                tabButton(id: "tools", icon: "paperplane.fill", title: "效率工具", tip: "剪贴板防回环同步、64KB 流式传文件、推网址与白名单快捷指令")
            }
            .padding(.horizontal, 18).padding(.bottom, 12)
        }
    }

    private func tabButton(id: String, icon: String, title: String, tip: String) -> some View {
        let on = activeTab == id
        return Button {
            guard activeTab != id else { return }
            if activeTab == "screen" { screenClient.disconnect(clearError: true) }
            activeTab = id
            lastProcessRev = 0
            loading = id != "screen"
            Task { await refreshOnce(renew: true) }
        } label: {
            HStack(spacing: 7) {
                Image(systemName: icon).foregroundStyle(on ? HubPalette.amber : HubPalette.inkSecondary)
                Text(title).font(.subheadline.weight(.semibold))
                    .foregroundStyle(on ? HubPalette.inkPrimary : HubPalette.inkSecondary)
            }
            .padding(.horizontal, 16).frame(minHeight: 42)
        }
        .buttonStyle(HubExactButtonStyle(
            fill: on ? HubPalette.bgCard : HubPalette.bgDeep,
            border: on ? HubPalette.amber : HubPalette.hairline,
            cornerRadius: 11
        ))
        .help(tip)
    }

    // MARK: - Audio Tab

    @ViewBuilder
    private func audioSection(_ snap: AudioSnapshot) -> some View {
        if !snap.supported {
            infoBanner(snap.error.isEmpty ? snap.note : snap.error, warning: !snap.ok)
        } else {
            if !snap.ok && !snap.error.isEmpty {
                infoBanner(snap.error, warning: true)
            }

            // Master Volume
            sectionCard(title: "系统主音量", subtitle: "调节当前默认音频输出设备的总体音量或一键静音") {
                HStack(spacing: 12) {
                    Button {
                        Task {
                            let next = await engine.sendAudioAction(targetDeviceId: activeEndpoint.id, action: AudioActionRequest(action: "setMasterMute", muted: !snap.masterMuted))
                            audioSnap = next
                        }
                    } label: {
                        HStack(spacing: 6) {
                            Image(systemName: snap.masterMuted ? "speaker.slash.fill" : "speaker.wave.2.fill")
                                .foregroundStyle(snap.masterMuted ? HubPalette.danger : HubPalette.amber)
                            Text(snap.masterMuted ? "已静音" : "静音")
                                .font(.subheadline.weight(.semibold))
                        }
                        .padding(.horizontal, 12).frame(minHeight: 44)
                    }
                    .buttonStyle(HubExactButtonStyle(
                        fill: snap.masterMuted ? HubPalette.dangerSoft : HubPalette.bgDeep,
                        border: snap.masterMuted ? HubPalette.danger : HubPalette.hairline,
                        cornerRadius: 11
                    ))
                    .help(snap.masterMuted ? "恢复系统声音" : "一键静音")

                    HubTactileSlider(value: snap.masterVolume, tint: snap.masterMuted ? HubPalette.inkMuted : HubPalette.amber) { val, ended in
                        audioSnap?.masterVolume = val
                        if val > 0.005 { audioSnap?.masterMuted = false }
                        throttledSend(ended: ended) {
                            let next = await engine.sendAudioAction(targetDeviceId: activeEndpoint.id, action: AudioActionRequest(action: "setMasterVolume", value: val))
                            if nowMillisCompat() >= lockSliderUntilMs { audioSnap = next }
                        }
                    }

                    Text("\(Int((snap.masterVolume * 100).rounded()))%")
                        .font(.headline.monospacedDigit())
                        .foregroundStyle(snap.masterMuted ? HubPalette.inkMuted : HubPalette.amber)
                        .frame(width: 48, alignment: .trailing)
                }
            }

            // Output Devices
            if !snap.devices.isEmpty {
                sectionCard(title: "音频输出设备", subtitle: "点击切换目标电脑的默认输出设备（耳机 / 音箱 / 外接显示器）") {
                    VStack(spacing: 8) {
                        ForEach(snap.devices) { dev in
                            Button {
                                Task {
                                    let next = await engine.sendAudioAction(targetDeviceId: activeEndpoint.id, action: AudioActionRequest(action: "setDefaultDevice", deviceId: dev.id))
                                    audioSnap = next
                                    if next.ok { showToast("已切换输出设备：\(dev.name)") }
                                }
                            } label: {
                                HStack(spacing: 10) {
                                    Image(systemName: dev.isDefault ? "checkmark.circle.fill" : "hifispeaker")
                                        .foregroundStyle(dev.isDefault ? HubPalette.amber : HubPalette.inkSecondary)
                                    Text(dev.name).font(.subheadline.weight(dev.isDefault ? .semibold : .regular))
                                        .foregroundStyle(HubPalette.inkPrimary).lineLimit(1)
                                    Spacer()
                                    Text(dev.isDefault ? "当前输出" : "点击切换")
                                        .font(.caption.weight(.medium))
                                        .foregroundStyle(dev.isDefault ? HubPalette.amber : HubPalette.inkMuted)
                                }
                                .padding(.horizontal, 14).frame(minHeight: 48)
                            }
                            .buttonStyle(HubExactButtonStyle(
                                fill: dev.isDefault ? HubPalette.amberSoft : HubPalette.bgDeep,
                                border: dev.isDefault ? HubPalette.amber : HubPalette.hairline,
                                cornerRadius: 12
                            ))
                        }
                    }
                }
            }

            // Per-Application Mixer
            sectionCard(title: "分应用音量混音", subtitle: snap.note.isEmpty ? "单独调节每个正在发声应用的音量与静音，不影响其他程序" : snap.note) {
                if snap.sessions.isEmpty {
                    Text("当前没有可独立调节的应用音频会话。打开播放器或浏览器发声后点刷新即可显示。")
                        .font(.footnote).foregroundStyle(HubPalette.inkMuted).padding(.vertical, 4)
                } else {
                    VStack(spacing: 9) {
                        ForEach(snap.sessions) { sess in
                            HStack(spacing: 10) {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(sess.name).font(.subheadline.weight(.semibold)).lineLimit(1)
                                    Text(sess.muted ? "已单独静音" : (sess.active ? "正在发声" : "空闲会话"))
                                        .font(.caption2)
                                        .foregroundStyle(sess.muted ? HubPalette.danger : (sess.active ? HubPalette.sage : HubPalette.inkMuted))
                                }
                                .frame(width: 110, alignment: .leading)

                                Button {
                                    Task {
                                        let next = await engine.sendAudioAction(targetDeviceId: activeEndpoint.id, action: AudioActionRequest(action: "setSessionMute", sessionId: sess.id, muted: !sess.muted))
                                        audioSnap = next
                                    }
                                } label: {
                                    Image(systemName: sess.muted ? "speaker.slash.fill" : "speaker.wave.2.fill")
                                        .foregroundStyle(sess.muted ? HubPalette.danger : HubPalette.inkPrimary)
                                        .frame(width: 42, height: 42)
                                }
                                .buttonStyle(HubExactButtonStyle(
                                    fill: sess.muted ? HubPalette.dangerSoft : HubPalette.bgCard,
                                    border: sess.muted ? HubPalette.danger : HubPalette.hairline,
                                    cornerRadius: 10
                                ))
                                .help(sess.muted ? "恢复 \(sess.name) 声音" : "单独静音 \(sess.name)")

                                HubTactileSlider(value: sess.volume, tint: sess.muted ? HubPalette.inkMuted : HubPalette.amber) { val, ended in
                                    if let idx = audioSnap?.sessions.firstIndex(where: { $0.id == sess.id }) {
                                        audioSnap?.sessions[idx].volume = val
                                    }
                                    throttledSend(ended: ended) {
                                        let next = await engine.sendAudioAction(targetDeviceId: activeEndpoint.id, action: AudioActionRequest(action: "setSessionVolume", sessionId: sess.id, value: val))
                                        if nowMillisCompat() >= lockSliderUntilMs { audioSnap = next }
                                    }
                                }

                                Text("\(Int((sess.volume * 100).rounded()))%")
                                    .font(.caption.bold().monospacedDigit())
                                    .frame(width: 38, alignment: .trailing)
                            }
                            .padding(.horizontal, 12).padding(.vertical, 8)
                            .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                            .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).stroke(HubPalette.hairline))
                        }
                    }
                }
            }
        }
    }

    // MARK: - Display & Power Tab

    @ViewBuilder
    private func displaySection(_ snap: DisplayPowerSnapshot) -> some View {
        if !snap.supported {
            infoBanner(snap.error.isEmpty ? snap.note : snap.error, warning: !snap.ok)
        } else {
            if !snap.ok && !snap.error.isEmpty {
                infoBanner(snap.error, warning: true)
            }

            if !snap.pendingPowerAction.isEmpty && snap.pendingPowerRemainingSec > 0 {
                let name = snap.pendingPowerAction == "restart" ? "重启" : "关机"
                Button {
                    Task {
                        let next = await engine.sendDisplayAction(targetDeviceId: activeEndpoint.id, action: DisplayPowerActionRequest(action: "cancelPower"))
                        displaySnap = next
                        showToast("已取消计划电源操作")
                    }
                } label: {
                    HStack {
                        Image(systemName: "exclamationmark.triangle.fill")
                        Text("目标电脑将在 \(snap.pendingPowerRemainingSec) 秒后\(name) — 点击立即取消")
                            .font(.subheadline.bold())
                    }
                    .foregroundStyle(.white)
                    .frame(maxWidth: .infinity, minHeight: 50)
                    .padding(.horizontal, 14)
                }
                .buttonStyle(HubExactButtonStyle(fill: Color(red: 196 / 255, green: 62 / 255, blue: 62 / 255), border: HubPalette.danger, cornerRadius: 14))
            }

            // Displays brightness
            sectionCard(title: "显示器亮度", subtitle: snap.note.isEmpty ? "独立调节目标设备的屏幕背光亮度" : snap.note) {
                VStack(spacing: 10) {
                    ForEach(snap.displays) { disp in
                        VStack(alignment: .leading, spacing: 6) {
                            HStack {
                                Text(disp.isPrimary ? "\(disp.name)（主屏）" : disp.name)
                                    .font(.subheadline.weight(.semibold))
                                Spacer()
                                Text(disp.supportsBrightness ? "\(Int((disp.brightness * 100).rounded()))%" : "不支持软件调光")
                                    .font(.subheadline.weight(.semibold).monospacedDigit())
                                    .foregroundStyle(disp.supportsBrightness ? HubPalette.amber : HubPalette.inkMuted)
                            }
                            if disp.supportsBrightness {
                                HubTactileSlider(value: disp.brightness, tint: HubPalette.amber) { val, ended in
                                    if let idx = displaySnap?.displays.firstIndex(where: { $0.id == disp.id }) {
                                        displaySnap?.displays[idx].brightness = val
                                    }
                                    throttledSend(ended: ended) {
                                        let next = await engine.sendDisplayAction(targetDeviceId: activeEndpoint.id, action: DisplayPowerActionRequest(action: "setBrightness", displayId: disp.id, value: val))
                                        if nowMillisCompat() >= lockSliderUntilMs { displaySnap = next }
                                    }
                                }
                            } else {
                                Text("外接显示器若支持 DDC/CI，请在显示器机身菜单中开启后点击右上角刷新。")
                                    .font(.caption).foregroundStyle(HubPalette.inkMuted)
                            }
                        }
                        .padding(12)
                        .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                        .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).stroke(HubPalette.hairline))
                    }
                }
            }

            // Safe Screen Actions
            sectionCard(title: "屏幕与防休眠", subtitle: "即时控制息屏、点亮、防休眠与锁屏，安全无数据丢失风险") {
                let cols = [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)]
                LazyVGrid(columns: cols, spacing: 10) {
                    actionTile(icon: "moon.fill", title: "熄灭显示器", subtitle: "立即关闭屏幕背光，移动鼠标或点唤醒点亮") {
                        sendDisplaySimple("displayOff", doneToast: "已发送息屏指令")
                    }
                    actionTile(icon: "sun.max.fill", title: "唤醒屏幕", subtitle: "向目标电脑发送点亮信号恢复显示") {
                        sendDisplaySimple("displayWake", doneToast: "已唤醒显示器")
                    }
                    actionTile(
                        icon: "bolt.shield.fill",
                        title: snap.keepAwake ? "防休眠 · 已开启" : "防休眠 · 已关闭",
                        subtitle: snap.keepAwake ? "正在阻止自动息屏与睡眠，点击恢复默认" : "开启后阻止自动息屏与休眠，下载听歌不中断",
                        active: snap.keepAwake
                    ) {
                        Task {
                            let next = await engine.sendDisplayAction(targetDeviceId: activeEndpoint.id, action: DisplayPowerActionRequest(action: "setKeepAwake", enabled: !snap.keepAwake))
                            displaySnap = next
                            showToast(next.keepAwake ? "已开启防休眠常亮" : "已关闭防休眠常亮")
                        }
                    }
                    actionTile(icon: "lock.fill", title: "锁定屏幕", subtitle: "立即锁屏回到登录界面，保护桌面隐私") {
                        sendDisplaySimple("lock", doneToast: "已锁定目标屏幕")
                    }
                }
            }

            // Guarded Power Actions
            sectionCard(
                title: "系统电源控制（高危操作）",
                subtitle: snap.allowRemotePower
                    ? "点击后会二次确认；重启与关机默认保留 5 秒可撤回倒计时"
                    : "目标电脑已在设置中关闭远程电源权限（仅本机允许执行）",
                danger: true
            ) {
                let cols = [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)]
                LazyVGrid(columns: cols, spacing: 10) {
                    actionTile(icon: "powersleep", title: "立即睡眠", subtitle: "电脑进入低功耗睡眠，按键随时唤醒", danger: true) {
                        confirmAction = .power("sleep")
                    }
                    actionTile(icon: "arrow.clockwise.circle.fill", title: "5 秒延迟重启", subtitle: "先倒计时 5 秒再重启，期间随时取消", danger: true) {
                        confirmAction = .power("restart")
                    }
                    actionTile(icon: "power", title: "5 秒延迟关机", subtitle: "先倒计时 5 秒再关机，期间随时取消", danger: true) {
                        confirmAction = .power("shutdown")
                    }
                }
            }
        }
    }

    // MARK: - Task Manager Tab (Zero-Subprocess Incremental Telemetry)

    @ViewBuilder
    private func processesSection(_ snap: ProcessSnapshot) -> some View {
        if !snap.supported {
            infoBanner(snap.error.isEmpty ? snap.note : snap.error, warning: !snap.ok)
        } else {
            if !snap.ok && !snap.error.isEmpty {
                infoBanner(snap.error, warning: true)
            } else if !snap.allowRemoteProcess && !activeEndpoint.isLocal {
                infoBanner("只读模式：目标电脑已在设置中关闭远程结束进程与启动应用权限（仍可查看实时监控）。", warning: false)
            }

            // 1. Live 4-Card Telemetry Strip (4 cols on Mac, 2x2 on iPhone)
            let m = snap.metrics
            let memPct = m.memTotalMb > 0 ? min(100, max(0, Double(m.memUsedMb) / Double(m.memTotalMb) * 100.0)) : 0
            let cpuTint = m.cpuPct >= 80 ? HubPalette.danger : (m.cpuPct >= 50 ? HubPalette.amber : HubPalette.sage)
            let memTint = memPct >= 85 ? HubPalette.danger : (memPct >= 65 ? HubPalette.amber : HubPalette.sage)
            let metricCols = [GridItem(.adaptive(minimum: 148), spacing: 10)]

            LazyVGrid(columns: metricCols, spacing: 10) {
                metricCard(
                    title: "处理器 CPU",
                    value: String(format: "%.1f%%", m.cpuPct),
                    sub: "共 \(m.processCount) 个进程",
                    fraction: m.cpuPct / 100.0,
                    tint: cpuTint
                )
                metricCard(
                    title: "内存 RAM",
                    value: String(format: "%.0f%%", memPct),
                    sub: String(format: "%.1f / %.1f GB", Double(m.memUsedMb) / 1024.0, Double(m.memTotalMb) / 1024.0),
                    fraction: memPct / 100.0,
                    tint: memTint
                )
                metricCard(
                    title: "网络流量",
                    value: "↓ \(formatRate(m.netRxKbps))",
                    sub: "↑ \(formatRate(m.netTxKbps))",
                    fraction: nil,
                    tint: HubPalette.amber
                )
                metricCard(
                    title: "磁盘读写",
                    value: "读 \(formatRate(m.diskReadKbps))",
                    sub: "写 \(formatRate(m.diskWriteKbps))",
                    fraction: nil,
                    tint: HubPalette.sage
                )
            }

            // 2. Search + Sort + Filter + Launcher Toolbar
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 8) {
                    Image(systemName: "magnifyingglass").foregroundStyle(HubPalette.inkMuted)
                    TextField("搜索进程名称或 PID（如 chrome / qqmusic）", text: $procQuery)
                        .textFieldStyle(.plain)
                        .font(.subheadline)
                        .foregroundStyle(HubPalette.inkPrimary)
                        .onChange(of: procQuery) { _ in
                            searchTask?.cancel()
                            searchTask = Task {
                                try? await Task.sleep(nanoseconds: 250_000_000)
                                if Task.isCancelled { return }
                                lastProcessRev = 0
                                await refreshOnce(renew: true)
                            }
                        }
                    if !procQuery.isEmpty {
                        Button {
                            procQuery = ""
                            lastProcessRev = 0
                            Task { await refreshOnce(renew: true) }
                        } label: {
                            Text("清空").font(.caption.weight(.semibold)).foregroundStyle(HubPalette.inkSecondary)
                                .padding(.horizontal, 8).frame(minHeight: 28)
                        }
                        .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgCard, cornerRadius: 8))
                    }
                }
                .padding(.horizontal, 12).frame(minHeight: 42)
                .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).stroke(HubPalette.hairline))

                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 8) {
                        procFilterPill("按 CPU", active: procSort == "cpu", tint: HubPalette.amber, tip: "按处理器占用降序") {
                            procSort = "cpu"; lastProcessRev = 0; Task { await refreshOnce(renew: true) }
                        }
                        procFilterPill("按内存", active: procSort == "mem", tint: HubPalette.amber, tip: "按内存占用降序") {
                            procSort = "mem"; lastProcessRev = 0; Task { await refreshOnce(renew: true) }
                        }
                        procFilterPill("按名称", active: procSort == "name", tint: HubPalette.amber, tip: "按进程名称排序") {
                            procSort = "name"; lastProcessRev = 0; Task { await refreshOnce(renew: true) }
                        }
                        procFilterPill(procAppsOnly ? "仅桌面应用 · 开" : "仅桌面应用", active: procAppsOnly, tint: HubPalette.sage, tip: "仅显示带可见桌面窗口的前台应用") {
                            procAppsOnly.toggle(); lastProcessRev = 0; Task { await refreshOnce(renew: true) }
                        }
                        procFilterPill(showLaunchDrawer ? "收起启动 (\(snap.apps.count))" : "启动应用 (\(snap.apps.count))", active: showLaunchDrawer, tint: HubPalette.amber, tip: "展开目标电脑白名单应用一键启动") {
                            showLaunchDrawer.toggle()
                        }
                    }
                }
            }
            .padding(14)
            .background(HubPalette.bgCard, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).stroke(HubPalette.hairline))

            // 3. Expandable Safe App Launcher
            if showLaunchDrawer {
                sectionCard(title: "快速启动应用", subtitle: "仅列出目标电脑本机白名单应用，点击即在目标电脑桌面打开") {
                    if snap.apps.isEmpty {
                        Text("目标电脑暂未发现可启动的桌面应用。").font(.footnote).foregroundStyle(HubPalette.inkMuted)
                    } else {
                        let cols = [GridItem(.adaptive(minimum: 185), spacing: 10)]
                        LazyVGrid(columns: cols, spacing: 10) {
                            ForEach(snap.apps) { app in
                                actionTile(icon: "play.circle.fill", title: app.name, subtitle: app.subtitle) {
                                    runProcessAction(ProcessActionRequest(action: "launch", appId: app.id), okToast: "已启动「\(app.name)」")
                                }
                            }
                        }
                    }
                }
            }

            // 4. Virtualized Top-80 Process List
            let canControl = snap.allowRemoteProcess || activeEndpoint.isLocal
            sectionCard(
                title: "运行中进程（显示 \(snap.processes.count) / 共 \(m.processCount)）",
                subtitle: snap.note.isEmpty ? "「关闭」温和退出，「强杀」强制结束并二次确认" : snap.note
            ) {
                if snap.processes.isEmpty {
                    Text("没有匹配当前筛选条件的进程，可清空搜索词或关闭「仅桌面应用」。")
                        .font(.footnote).foregroundStyle(HubPalette.inkMuted).padding(.vertical, 6)
                } else {
                    LazyVStack(spacing: 8) {
                        ForEach(snap.processes) { proc in
                            processRow(proc, canControl: canControl)
                        }
                    }
                }
            }
        }
    }

    private func processRow(_ proc: ProcessItem, canControl: Bool) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(alignment: .center, spacing: 8) {
                VStack(alignment: .leading, spacing: 3) {
                    HStack(spacing: 6) {
                        Text(proc.name)
                            .font(.subheadline.weight(.semibold))
                            .foregroundStyle(HubPalette.inkPrimary)
                            .lineLimit(1)
                        if proc.hasWindow {
                            Text("桌面应用")
                                .font(.caption2.weight(.semibold))
                                .foregroundStyle(HubPalette.amber)
                                .padding(.horizontal, 6).padding(.vertical, 2)
                                .background(HubPalette.amberSoft, in: RoundedRectangle(cornerRadius: 6, style: .continuous))
                        } else if proc.isProtected {
                            Text("系统保护")
                                .font(.caption2.weight(.semibold))
                                .foregroundStyle(HubPalette.sage)
                                .padding(.horizontal, 6).padding(.vertical, 2)
                                .background(HubPalette.sage.opacity(0.16), in: RoundedRectangle(cornerRadius: 6, style: .continuous))
                        }
                    }
                    Text("PID \(proc.pid) · \(proc.threads) 线程")
                        .font(.caption2).foregroundStyle(HubPalette.inkMuted)
                }
                Spacer(minLength: 4)
                VStack(alignment: .trailing, spacing: 2) {
                    Text(String(format: "CPU %.1f%%", proc.cpuPct))
                        .font(.caption.bold().monospacedDigit())
                        .foregroundStyle(proc.cpuPct >= 40 ? HubPalette.danger : (proc.cpuPct >= 10 ? HubPalette.amber : HubPalette.inkSecondary))
                    Text(formatMemory(proc.memMb))
                        .font(.caption.monospacedDigit())
                        .foregroundStyle(HubPalette.inkPrimary)
                }
            }

            HStack(spacing: 8) {
                if proc.canFocus && canControl {
                    Button {
                        runProcessAction(ProcessActionRequest(action: "focus", pid: proc.pid), okToast: "已置顶「\(proc.name)」")
                    } label: {
                        Text("置顶窗口").font(.caption.weight(.semibold))
                            .padding(.horizontal, 12).frame(minHeight: 38)
                    }
                    .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgCard, cornerRadius: 10))
                    .help("将「\(proc.name)」切到目标电脑最前")
                }

                if proc.isProtected {
                    Text("系统关键进程 · 禁止远程结束")
                        .font(.caption2).foregroundStyle(HubPalette.sage)
                        .padding(.horizontal, 10).frame(minHeight: 34)
                        .background(HubPalette.sage.opacity(0.12), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
                } else if canControl {
                    if proc.hasWindow {
                        Button {
                            runProcessAction(ProcessActionRequest(action: "close", pid: proc.pid), okToast: "已温和关闭「\(proc.name)」")
                        } label: {
                            Text("温和关闭").font(.caption.weight(.semibold))
                                .padding(.horizontal, 12).frame(minHeight: 38)
                        }
                        .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgCard, cornerRadius: 10))
                        .help("发送常规关闭请求，允许程序提示保存")
                    }

                    Button {
                        confirmAction = .killProcess(proc)
                    } label: {
                        Text("强杀进程").font(.caption.weight(.bold))
                            .foregroundStyle(Color(red: 1, green: 0.82, blue: 0.82))
                            .padding(.horizontal, 12).frame(minHeight: 38)
                    }
                    .buttonStyle(HubExactButtonStyle(fill: HubPalette.dangerSoft, border: HubPalette.danger.opacity(0.55), cornerRadius: 10))
                    .help("强制终止进程「\(proc.name)」(需二次确认)")
                }
                Spacer(minLength: 0)
            }
        }
        .padding(12)
        .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 13, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 13, style: .continuous)
                .stroke(proc.hasWindow ? HubPalette.amber.opacity(0.32) : HubPalette.hairline)
        )
    }

    private func metricCard(title: String, value: String, sub: String, fraction: Double?, tint: Color) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.caption).foregroundStyle(HubPalette.inkSecondary)
            Text(value).font(.title3.bold().monospacedDigit()).foregroundStyle(tint).lineLimit(1)
            Text(sub).font(.caption2.monospacedDigit()).foregroundStyle(HubPalette.inkMuted).lineLimit(1)
            if let f = fraction {
                GeometryReader { geo in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Color.white.opacity(0.16)).frame(height: 5)
                        Capsule().fill(tint).frame(width: max(4, geo.size.width * CGFloat(min(1, max(0, f)))), height: 5)
                    }
                }
                .frame(height: 6)
                .padding(.top, 4)
            }
        }
        .padding(13)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(HubPalette.bgCard, in: RoundedRectangle(cornerRadius: 14, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).stroke(HubPalette.hairline))
    }

    private func procFilterPill(_ label: String, active: Bool, tint: Color, tip: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label)
                .font(.caption.weight(active ? .semibold : .regular))
                .foregroundStyle(active ? tint : HubPalette.inkSecondary)
                .padding(.horizontal, 12).frame(minHeight: 38)
        }
        .buttonStyle(HubExactButtonStyle(
            fill: active ? tint.opacity(0.18) : HubPalette.bgDeep,
            border: active ? tint : HubPalette.hairline,
            cornerRadius: 10
        ))
        .help(tip)
    }

    private func runProcessAction(_ req: ProcessActionRequest, okToast: String) {
        Task {
            let next = await engine.sendProcessAction(targetDeviceId: activeEndpoint.id, action: req)
            showToast(next.ok ? okToast : next.error)
            if activeTab == "processes" {
                lastProcessRev = 0
                await refreshOnce(renew: true)
            }
        }
    }

    private func formatMemory(_ mb: Double) -> String {
        mb >= 1024 ? String(format: "%.2f GB", mb / 1024.0) : String(format: "%.0f MB", mb)
    }

    private func formatRate(_ kbps: Double) -> String {
        kbps >= 1024 ? String(format: "%.1f MB/s", kbps / 1024.0) : String(format: "%.0f KB/s", kbps)
    }

    private func formatBytes(_ bytes: Int64) -> String {
        if bytes >= 1_073_741_824 { return String(format: "%.2f GB", Double(bytes) / 1_073_741_824.0) }
        if bytes >= 1_048_576 { return String(format: "%.1f MB", Double(bytes) / 1_048_576.0) }
        if bytes >= 1024 { return String(format: "%.0f KB", Double(bytes) / 1024.0) }
        return "\(bytes) B"
    }

    // MARK: - Productivity Tools Tab (Clipboard + Streaming File + URL + Whitelisted Actions)

    @ViewBuilder
    private func toolsSection(_ snap: ToolsSnapshot) -> some View {
        if !snap.supported {
            infoBanner(snap.error.isEmpty ? snap.note : snap.error, warning: !snap.ok)
        } else {
            if !snap.ok && !snap.error.isEmpty {
                infoBanner(snap.error, warning: true)
            }

            // 1. Clipboard Sync Card
            sectionCard(title: "跨端剪贴板快传与同步", subtitle: "一键互传本机与目标电脑的剪贴板，支持 SHA-256 防回环同步") {
                VStack(alignment: .leading, spacing: 10) {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("目标设备剪贴板预览").font(.caption2).foregroundStyle(HubPalette.inkMuted)
                        Text(snap.clipboardPreview.isEmpty ? "目标设备剪贴板当前为空或为非文本内容" : snap.clipboardPreview)
                            .font(.footnote)
                            .foregroundStyle(snap.clipboardPreview.isEmpty ? HubPalette.inkMuted : HubPalette.inkPrimary)
                            .lineLimit(3)
                    }
                    .padding(12)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).stroke(HubPalette.hairline))

                    let cols = [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)]
                    LazyVGrid(columns: cols, spacing: 10) {
                        actionTile(icon: "arrow.up.doc.fill", title: "推送本机剪贴板", subtitle: "将本机当前剪贴板写入目标电脑") {
                            let local = readLocalPasteboard()
                            guard !local.isEmpty else { showToast("本机剪贴板当前为空"); return }
                            Task {
                                let res = await engine.pushClipboard(targetDeviceId: activeEndpoint.id, text: local, auto: false)
                                showToast(res.ok ? "已将本机剪贴板推送至目标电脑" : res.error)
                                await refreshOnce(renew: true)
                            }
                        }
                        actionTile(icon: "arrow.down.doc.fill", title: "拉取对方剪贴板", subtitle: "读取目标电脑剪贴板复制到本机") {
                            Task {
                                let res = await engine.fetchRemoteClipboard(targetDeviceId: activeEndpoint.id)
                                guard res.ok else { showToast(res.error); return }
                                guard !res.text.isEmpty else { showToast("目标电脑剪贴板为空"); return }
                                writeLocalPasteboard(res.text)
                                showToast("已复制目标电脑剪贴板到本机")
                            }
                        }
                    }

                    HStack(spacing: 8) {
                        TextField("输入任意文字（如验证码、口令）发往对方剪贴板", text: $clipDraft)
                            .textFieldStyle(.plain)
                            .font(.subheadline)
                            .padding(.horizontal, 12).frame(minHeight: 42)
                            .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 11, style: .continuous))
                            .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(HubPalette.hairline))

                        Button {
                            let txt = clipDraft
                            guard !txt.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return }
                            Task {
                                let res = await engine.pushClipboard(targetDeviceId: activeEndpoint.id, text: txt, auto: false)
                                if res.ok { clipDraft = "" }
                                showToast(res.ok ? "已写入目标电脑剪贴板" : res.error)
                                await refreshOnce(renew: true)
                            }
                        } label: {
                            Text("发送文字").font(.subheadline.weight(.semibold))
                                .foregroundStyle(HubPalette.amber)
                                .padding(.horizontal, 14).frame(minHeight: 42)
                        }
                        .buttonStyle(HubExactButtonStyle(fill: HubPalette.amberSoft, border: HubPalette.amber, cornerRadius: 11))
                    }

                    #if os(macOS)
                    HStack {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(engine.autoClipboardSync ? "本机后台自动同步 · 已开启" : "本机后台自动同步 · 已关闭")
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(engine.autoClipboardSync ? HubPalette.sage : HubPalette.inkPrimary)
                            Text("开启后仅监测 changeCount 变化并按 SHA-256 防回环同步，关闭时零后台计时")
                                .font(.caption2).foregroundStyle(HubPalette.inkMuted)
                        }
                        Spacer()
                        Button {
                            let next = !engine.autoClipboardSync
                            engine.setAutoClipboardSync(next)
                            showToast(next ? "已开启后台自动剪贴板同步" : "已关闭后台自动剪贴板同步")
                        } label: {
                            Text(engine.autoClipboardSync ? "关闭" : "开启")
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(engine.autoClipboardSync ? HubPalette.sage : HubPalette.inkPrimary)
                                .padding(.horizontal, 14).frame(minHeight: 36)
                        }
                        .buttonStyle(HubExactButtonStyle(
                            fill: engine.autoClipboardSync ? HubPalette.sage.opacity(0.18) : HubPalette.bgDeep,
                            border: engine.autoClipboardSync ? HubPalette.sage : HubPalette.hairline,
                            cornerRadius: 10
                        ))
                    }
                    .padding(11)
                    .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 11, style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(HubPalette.hairline))
                    #endif
                }
            }

            // 2. Open URL Card
            sectionCard(title: "推送网址到目标电脑浏览器", subtitle: "安全护栏：仅放行 http:// 与 https:// 网页链接") {
                VStack(spacing: 8) {
                    HStack(spacing: 8) {
                        TextField("输入网址，如 https://github.com", text: $urlDraft)
                            .textFieldStyle(.plain)
                            .font(.subheadline)
                            .padding(.horizontal, 12).frame(minHeight: 42)
                            .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 11, style: .continuous))
                            .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(HubPalette.hairline))

                        Button {
                            let targetUrl = urlDraft.trimmingCharacters(in: .whitespacesAndNewlines)
                            guard !targetUrl.isEmpty else { return }
                            Task {
                                let res = await engine.sendOpenUrl(targetDeviceId: activeEndpoint.id, url: targetUrl)
                                if res.ok { urlDraft = "" }
                                showToast(res.ok ? res.message : res.error)
                            }
                        } label: {
                            Text("打开网页").font(.subheadline.weight(.semibold))
                                .foregroundStyle(HubPalette.amber)
                                .padding(.horizontal, 14).frame(minHeight: 42)
                        }
                        .buttonStyle(HubExactButtonStyle(fill: HubPalette.amberSoft, border: HubPalette.amber, cornerRadius: 11))
                    }

                    Button {
                        let clip = readLocalPasteboard().trimmingCharacters(in: .whitespacesAndNewlines)
                        let lower = clip.lowercased()
                        guard lower.hasPrefix("http://") || lower.hasPrefix("https://") else {
                            showToast("本机剪贴板中未检测到 http/https 网址")
                            return
                        }
                        Task {
                            let res = await engine.sendOpenUrl(targetDeviceId: activeEndpoint.id, url: clip)
                            showToast(res.ok ? res.message : res.error)
                        }
                    } label: {
                        Label("直接发送本机剪贴板里的网址并在对方打开", systemImage: "link")
                            .font(.caption.weight(.semibold))
                            .frame(maxWidth: .infinity, minHeight: 40)
                    }
                    .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgDeep, cornerRadius: 10))
                }
            }

            // 3. Streaming File Transfer Card
            sectionCard(title: "流式快传文件（零内存暴涨）", subtitle: "64 KB 分块直写目标电脑 Downloads/SoundIsle，自动完成 SHA-256 完整性校验") {
                VStack(alignment: .leading, spacing: 10) {
                    actionTile(
                        icon: sendingFile ? "hourglass" : "square.and.arrow.up.fill",
                        title: sendingFile ? "正在流式发送文件…" : "选择文件发送到目标电脑",
                        subtitle: snap.receiveDir.isEmpty ? "保存到目标电脑 Downloads/SoundIsle" : "接收目录：\(snap.receiveDir)",
                        active: true
                    ) {
                        guard !sendingFile else { return }
                        pickAndSendFile()
                    }

                    if !snap.recentFiles.isEmpty {
                        Text("目标设备最近收到的文件").font(.caption.weight(.semibold)).foregroundStyle(HubPalette.inkSecondary)
                        ForEach(snap.recentFiles.prefix(5)) { f in
                            HStack {
                                Image(systemName: "doc.fill").foregroundStyle(HubPalette.amber)
                                Text(f.fileName).font(.caption.weight(.medium)).lineLimit(1)
                                Spacer()
                                Text(formatBytes(f.sizeBytes)).font(.caption2.monospacedDigit()).foregroundStyle(HubPalette.inkMuted)
                            }
                            .padding(.horizontal, 11).padding(.vertical, 8)
                            .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                            .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).stroke(HubPalette.hairline))
                        }
                    }
                }
            }

            // 4. Host-Whitelisted Quick Actions
            sectionCard(title: "本机白名单快捷指令", subtitle: "严格限制在目标电脑本机预设白名单内，不开放任何远程 Shell") {
                let cols = [GridItem(.adaptive(minimum: 220), spacing: 10)]
                LazyVGrid(columns: cols, spacing: 10) {
                    ForEach(snap.actions) { act in
                        actionTile(icon: quickActionIcon(act.id), title: act.name, subtitle: act.subtitle) {
                            Task {
                                let res = await engine.runQuickAction(targetDeviceId: activeEndpoint.id, actionId: act.id)
                                showToast(res.ok ? res.message : res.error)
                                if act.id == "empty_clipboard" { await refreshOnce(renew: true) }
                            }
                        }
                    }
                }
            }
        }
    }

    private func quickActionIcon(_ id: String) -> String {
        switch id {
        case "open_downloads": return "folder.fill"
        case "show_desktop", "open_desktop": return "macwindow"
        case "empty_clipboard": return "trash.fill"
        case "open_sound_settings": return "speaker.wave.2.fill"
        case "open_display_settings": return "display"
        case "open_network_settings": return "wifi"
        default: return "bolt.fill"
        }
    }

    private func readLocalPasteboard() -> String {
        #if os(macOS)
        return NSPasteboard.general.string(forType: .string) ?? ""
        #else
        return UIPasteboard.general.string ?? ""
        #endif
    }

    private func writeLocalPasteboard(_ text: String) {
        #if os(macOS)
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
        #else
        UIPasteboard.general.string = text
        #endif
    }

    private func pickAndSendFile() {
        #if os(macOS)
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.prompt = "发送文件"
        if panel.runModal() == .OK, let url = panel.url {
            sendSelectedFile(url)
        }
        #else
        showFileImporter = true
        #endif
    }

    private func sendSelectedFile(_ url: URL) {
        let tid = activeEndpoint.id
        sendingFile = true
        Task {
            let res = await engine.sendFile(targetDeviceId: tid, fileURL: url)
            sendingFile = false
            showToast(res.ok ? "\(res.message)（\(formatBytes(res.sizeBytes))）" : res.error)
            await refreshOnce(renew: true)
        }
    }

    // MARK: - Phase 4 Remote Desktop Tab (On-Demand TCP 53319 + Trackpad / Direct Touch)

    private func currentScreenPreset() -> (maxW: Int, maxFps: Int, quality: Int) {
        switch screenPresetIdx {
        case 0: return (960, 15, 62)
        case 2: return (1600, 30, 80)
        default: return (1280, 24, 72)
        }
    }

    @ViewBuilder
    private func screenSection() -> some View {
        if activeEndpoint.isMobile {
            infoBanner("手机端（iOS / Android）暂不作为远程桌面被控端；请切换到局域网 Windows 或 Mac 电脑即可开启实时看屏与键鼠操控。", warning: false)
        } else {
            if !screenClient.errorMessage.isEmpty {
                infoBanner(screenClient.errorMessage, warning: true)
            } else if screenClient.connected, let st = screenClient.hostStatus, !st.note.isEmpty {
                infoBanner(st.note, warning: !st.inputAllowed)
            }

            // 1. Connection & Preset Toolbar
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 8) {
                    Button {
                        if screenClient.connected || screenClient.connecting {
                            screenClient.disconnect(clearError: true)
                        } else {
                            guard let ep = engine.resolveStreamEndpoint(targetDeviceId: activeEndpoint.id) else {
                                showToast("目标设备离线或未获取到局域网地址")
                                return
                            }
                            let p = currentScreenPreset()
                            screenClient.connect(
                                hostIP: ep.ip,
                                streamPort: ep.port,
                                config: ScreenHelloConfig(displayIndex: screenDisplayIdx, maxWidth: p.maxW, maxFps: p.maxFps, quality: p.quality)
                            )
                        }
                    } label: {
                        Label(
                            screenClient.connected ? "断开连接" : (screenClient.connecting ? "正在连接…" : "连接远程桌面"),
                            systemImage: screenClient.connected ? "xmark.circle.fill" : "play.rectangle.fill"
                        )
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(screenClient.connected ? Color(red: 1, green: 0.82, blue: 0.82) : HubPalette.amber)
                        .padding(.horizontal, 14).frame(minHeight: 42)
                    }
                    .buttonStyle(HubExactButtonStyle(
                        fill: screenClient.connected ? HubPalette.dangerSoft : HubPalette.amberSoft,
                        border: screenClient.connected ? HubPalette.danger : HubPalette.amber,
                        cornerRadius: 11
                    ))

                    Spacer(minLength: 4)

                    Text(screenClient.statsText.isEmpty ? "未连接 · 零占用" : screenClient.statsText)
                        .font(.caption.monospacedDigit())
                        .foregroundStyle(HubPalette.inkSecondary)
                        .lineLimit(1)
                }

                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 8) {
                        let presetNames = ["流畅 960p", "均衡 1280p", "清晰 1600p"]
                        ForEach(0..<presetNames.count, id: \.self) { idx in
                            let on = screenPresetIdx == idx
                            procFilterPill(presetNames[idx], active: on, tint: HubPalette.amber, tip: "切换远程桌面清晰度与帧率") {
                                screenPresetIdx = idx
                                if screenClient.connected {
                                    let p = currentScreenPreset()
                                    screenClient.reconfig(ScreenHelloConfig(displayIndex: screenDisplayIdx, maxWidth: p.maxW, maxFps: p.maxFps, quality: p.quality))
                                }
                            }
                        }

                        #if os(iOS)
                        procFilterPill(
                            trackpadMode ? "触控板模式" : "直触点击模式",
                            active: trackpadMode,
                            tint: HubPalette.sage,
                            tip: trackpadMode ? "单指滑动移指针、轻点左键、双指轻点右键、双指滑动滚轮" : "点哪按哪，适合大屏直接点击"
                        ) {
                            trackpadMode.toggle()
                            showToast(trackpadMode ? "触控板模式：单指移指针/轻点左键，双指右键/滚轮" : "直触模式：点击即定位并左键")
                        }
                        #endif

                        if let displays = screenClient.hostStatus?.displays, displays.count > 1 {
                            ForEach(displays) { d in
                                procFilterPill(d.name, active: d.index == screenDisplayIdx, tint: HubPalette.sage, tip: "切换到 \(d.name)") {
                                    screenDisplayIdx = d.index
                                    let p = currentScreenPreset()
                                    screenClient.reconfig(ScreenHelloConfig(displayIndex: d.index, maxWidth: p.maxW, maxFps: p.maxFps, quality: p.quality))
                                }
                            }
                        }
                    }
                }
            }
            .padding(14)
            .background(HubPalette.bgCard, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).stroke(HubPalette.hairline))

            // 2. Interactive Desktop Canvas (Native AppKit mouse/wheel/keyboard on macOS; dedicated UIKit trackpad/direct-touch on iOS)
            let aspect: CGFloat = (screenClient.frameWidth > 0 && screenClient.frameHeight > 0)
                ? CGFloat(screenClient.frameWidth) / CGFloat(screenClient.frameHeight)
                : 16.0 / 9.0

            ZStack {
                RoundedRectangle(cornerRadius: 16, style: .continuous)
                    .fill(Color(red: 6 / 255, green: 10 / 255, blue: 19 / 255))

                if let img = screenClient.latestImage {
                    GeometryReader { geo in
                        ZStack(alignment: .topLeading) {
                            #if os(macOS)
                            Image(nsImage: img)
                                .resizable()
                                .frame(width: geo.size.width, height: geo.size.height)
                            MacRemoteInputOverlay(
                                displayIndex: UInt8(screenDisplayIdx),
                                hostPlatform: screenClient.hostStatus?.hostPlatform ?? "windows",
                                onMouse: { ev, nx, ny, wd, whd in
                                    cursorNormX = nx
                                    cursorNormY = ny
                                    screenClient.sendMouse(eventType: ev, normX: nx, normY: ny, wheelDelta: wd, wheelHDelta: whd, displayIndex: UInt8(screenDisplayIdx))
                                },
                                onKey: { ev, mods, code in
                                    screenClient.sendKey(eventType: ev, modifiers: mods, canonicalKey: code)
                                }
                            )
                            .frame(width: geo.size.width, height: geo.size.height)
                            #else
                            Image(uiImage: img)
                                .resizable()
                                .frame(width: geo.size.width, height: geo.size.height)
                            IOSRemoteTouchOverlay(
                                trackpadMode: trackpadMode,
                                cursorNormX: $cursorNormX,
                                cursorNormY: $cursorNormY,
                                onMouse: { ev, nx, ny, wd, whd in
                                    screenClient.sendMouse(eventType: ev, normX: nx, normY: ny, wheelDelta: wd, wheelHDelta: whd, displayIndex: UInt8(screenDisplayIdx))
                                }
                            )
                            .frame(width: geo.size.width, height: geo.size.height)

                            if trackpadMode {
                                Circle()
                                    .fill(HubPalette.amber.opacity(0.88))
                                    .overlay(Circle().stroke(Color.white, lineWidth: 1.5))
                                    .frame(width: 12, height: 12)
                                    .offset(
                                        x: max(0, min(geo.size.width - 12, CGFloat(cursorNormX) * geo.size.width - 6)),
                                        y: max(0, min(geo.size.height - 12, CGFloat(cursorNormY) * geo.size.height - 6))
                                    )
                                    .allowsHitTesting(false)
                            }
                            #endif
                        }
                    }
                    .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
                } else {
                    VStack(spacing: 8) {
                        Image(systemName: "desktopcomputer")
                            .font(.system(size: 32)).foregroundStyle(HubPalette.inkMuted)
                        Text(screenClient.connecting ? "正在握手并等待首帧画面…" : "按需远程桌面已就绪（当前零采集、零流量）")
                            .font(.subheadline.weight(.semibold)).foregroundStyle(HubPalette.inkPrimary)
                        Text("画面静止自动降为 0 fps · 切离页面或断网 3.5 秒自动销毁采集流")
                            .font(.caption).foregroundStyle(HubPalette.inkSecondary).multilineTextAlignment(.center)
                    }
                    .padding(24)
                }
            }
            .aspectRatio(aspect, contentMode: .fit)
            .frame(maxWidth: .infinity, minHeight: 220, maxHeight: 430)
            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).stroke(HubPalette.hairline))

            // 3. Mouse Assist & Quick Shortcut + Unicode Text Bar
            VStack(alignment: .leading, spacing: 10) {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 8) {
                        screenBtn("左键单击") {
                            screenClient.sendMouse(eventType: ScreenStreamConst.mouseLeftDown, normX: cursorNormX, normY: cursorNormY, displayIndex: UInt8(screenDisplayIdx))
                            screenClient.sendMouse(eventType: ScreenStreamConst.mouseLeftUp, normX: cursorNormX, normY: cursorNormY, displayIndex: UInt8(screenDisplayIdx))
                        }
                        screenBtn("双击") {
                            screenClient.sendMouse(eventType: ScreenStreamConst.mouseDoubleClick, normX: cursorNormX, normY: cursorNormY, displayIndex: UInt8(screenDisplayIdx))
                        }
                        screenBtn("右键菜单") {
                            screenClient.sendMouse(eventType: ScreenStreamConst.mouseRightDown, normX: cursorNormX, normY: cursorNormY, displayIndex: UInt8(screenDisplayIdx))
                            screenClient.sendMouse(eventType: ScreenStreamConst.mouseRightUp, normX: cursorNormX, normY: cursorNormY, displayIndex: UInt8(screenDisplayIdx))
                        }
                        screenBtn("上滚") {
                            screenClient.sendMouse(eventType: ScreenStreamConst.mouseWheel, normX: cursorNormX, normY: cursorNormY, wheelDelta: 3, displayIndex: UInt8(screenDisplayIdx))
                        }
                        screenBtn("下滚") {
                            screenClient.sendMouse(eventType: ScreenStreamConst.mouseWheel, normX: cursorNormX, normY: cursorNormY, wheelDelta: -3, displayIndex: UInt8(screenDisplayIdx))
                        }
                    }
                }

                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 8) {
                        screenBtn("Esc") { screenClient.sendKey(eventType: ScreenStreamConst.keyTap, modifiers: 0, canonicalKey: ScreenStreamConst.keyEscape) }
                        screenBtn("回车") { screenClient.sendKey(eventType: ScreenStreamConst.keyTap, modifiers: 0, canonicalKey: ScreenStreamConst.keyReturn) }
                        screenBtn("退格") { screenClient.sendKey(eventType: ScreenStreamConst.keyTap, modifiers: 0, canonicalKey: ScreenStreamConst.keyBackspace) }
                        screenBtn("复制") { screenClient.sendKey(eventType: ScreenStreamConst.keyTap, modifiers: 0, canonicalKey: ScreenStreamConst.keyCopy) }
                        screenBtn("粘贴") { screenClient.sendKey(eventType: ScreenStreamConst.keyTap, modifiers: 0, canonicalKey: ScreenStreamConst.keyPaste) }
                        screenBtn("撤销") { screenClient.sendKey(eventType: ScreenStreamConst.keyTap, modifiers: 0, canonicalKey: ScreenStreamConst.keyUndo) }
                        screenBtn("切窗口") { screenClient.sendKey(eventType: ScreenStreamConst.keyTap, modifiers: 0, canonicalKey: ScreenStreamConst.keyTaskSwitch) }
                        screenBtn("显示桌面") { screenClient.sendKey(eventType: ScreenStreamConst.keyTap, modifiers: 0, canonicalKey: ScreenStreamConst.keyShowDesktop) }
                    }
                }

                HStack(spacing: 8) {
                    TextField("输入中文、英文或符号直接键入目标电脑", text: $screenTextDraft)
                        .textFieldStyle(.plain)
                        .font(.subheadline)
                        .padding(.horizontal, 12).frame(minHeight: 42)
                        .background(HubPalette.bgDeep, in: RoundedRectangle(cornerRadius: 11, style: .continuous))
                        .overlay(RoundedRectangle(cornerRadius: 11, style: .continuous).stroke(HubPalette.hairline))

                    Button {
                        guard !screenTextDraft.isEmpty else { return }
                        guard screenClient.connected else { showToast("请先连接远程桌面"); return }
                        screenClient.sendText(screenTextDraft)
                        screenTextDraft = ""
                    } label: {
                        Text("输入文字").font(.subheadline.weight(.semibold))
                            .foregroundStyle(HubPalette.amber)
                            .padding(.horizontal, 14).frame(minHeight: 42)
                    }
                    .buttonStyle(HubExactButtonStyle(fill: HubPalette.amberSoft, border: HubPalette.amber, cornerRadius: 11))
                }
            }
            .padding(14)
            .background(HubPalette.bgCard, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).stroke(HubPalette.hairline))
        }
    }

    private func screenBtn(_ label: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label).font(.caption.weight(.semibold))
                .foregroundStyle(HubPalette.inkPrimary)
                .padding(.horizontal, 12).frame(minHeight: 40)
        }
        .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgDeep, cornerRadius: 10))
    }

    // MARK: - Helpers

    private func sectionCard<Content: View>(title: String, subtitle: String, danger: Bool = false, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 3) {
                Text(title).font(.headline).foregroundStyle(danger ? Color(red: 1, green: 0.78, blue: 0.78) : HubPalette.inkPrimary)
                Text(subtitle).font(.caption).foregroundStyle(HubPalette.inkSecondary)
            }
            content()
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(HubPalette.bgCard, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).stroke(danger ? HubPalette.danger.opacity(0.38) : HubPalette.hairline))
    }

    private func actionTile(icon: String, title: String, subtitle: String, active: Bool = false, danger: Bool = false, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(alignment: .center, spacing: 11) {
                Image(systemName: icon)
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(danger ? HubPalette.danger : (active ? HubPalette.amber : HubPalette.inkPrimary))
                    .frame(width: 36, height: 36)
                    .background(
                        RoundedRectangle(cornerRadius: 10, style: .continuous)
                            .fill(danger ? HubPalette.danger.opacity(0.20) : (active ? HubPalette.amber.opacity(0.22) : Color.white.opacity(0.08)))
                    )
                VStack(alignment: .leading, spacing: 3) {
                    Text(title).font(.subheadline.weight(.semibold))
                        .foregroundStyle(danger ? Color(red: 1, green: 0.84, blue: 0.84) : HubPalette.inkPrimary)
                        .lineLimit(1)
                    Text(subtitle).font(.caption2).foregroundStyle(danger ? Color(red: 0.92, green: 0.68, blue: 0.68) : HubPalette.inkSecondary)
                        .multilineTextAlignment(.leading).fixedSize(horizontal: false, vertical: true)
                }
                Spacer(minLength: 0)
            }
            .padding(12)
            .frame(maxWidth: .infinity, minHeight: 68, alignment: .leading)
        }
        .buttonStyle(HubExactButtonStyle(
            fill: danger ? HubPalette.dangerSoft : (active ? HubPalette.amberSoft : HubPalette.bgDeep),
            border: danger ? HubPalette.danger.opacity(0.55) : (active ? HubPalette.amber : HubPalette.hairline),
            cornerRadius: 13
        ))
        .help("\(title)：\(subtitle)")
    }

    private func infoBanner(_ text: String, warning: Bool) -> some View {
        HStack(spacing: 10) {
            Image(systemName: warning ? "exclamationmark.circle.fill" : "info.circle.fill")
                .foregroundStyle(warning ? HubPalette.danger : HubPalette.amber)
            Text(text).font(.subheadline).foregroundStyle(HubPalette.inkSecondary)
            Spacer()
        }
        .padding(14)
        .background(warning ? HubPalette.dangerSoft : HubPalette.bgCard, in: RoundedRectangle(cornerRadius: 13, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 13, style: .continuous).stroke(warning ? HubPalette.danger : HubPalette.hairline))
    }

    private func switchTarget(_ id: String) {
        guard targetId != id else { return }
        let prev = targetId
        targetId = id
        screenClient.disconnect(clearError: true)
        audioSnap = nil
        displaySnap = nil
        processSnap = nil
        toolsSnap = nil
        lastProcessRev = 0
        loading = true
        Task {
            await engine.releaseLease(targetDeviceId: prev)
            await refreshOnce(renew: true)
        }
    }

    private func startLeaseLoop() {
        pollTask?.cancel()
        pollTask = Task {
            await refreshOnce(renew: true)
            while !Task.isCancelled {
                let waitNs: UInt64 = activeTab == "processes" ? 2_500_000_000 : (activeTab == "tools" ? 5_000_000_000 : 3_000_000_000)
                try? await Task.sleep(nanoseconds: waitNs)
                if Task.isCancelled { break }
                await refreshOnce(renew: true)
            }
        }
    }

    private func refreshOnce(renew: Bool) async {
        let tid = activeEndpoint.id
        let tab = activeTab
        if tab == "screen" {
            loading = false
            return
        }
        if renew { await engine.renewLease(targetDeviceId: tid, topics: [tab]) }
        if nowMillisCompat() < lockSliderUntilMs { return }
        if tab == "audio" {
            let snap = await engine.fetchAudioSnapshot(targetDeviceId: tid)
            if activeEndpoint.id == tid && activeTab == "audio" && nowMillisCompat() >= lockSliderUntilMs {
                audioSnap = snap
                loading = false
            }
        } else if tab == "processes" {
            let snap = await engine.fetchProcessSnapshot(
                targetDeviceId: tid,
                sinceRev: lastProcessRev,
                sort: procSort,
                query: procQuery,
                appsOnly: procAppsOnly,
                limit: 80
            )
            if activeEndpoint.id == tid && activeTab == "processes" {
                if snap.unchanged, var existing = processSnap {
                    existing.metrics = snap.metrics
                    processSnap = existing
                } else {
                    processSnap = snap
                    lastProcessRev = snap.rev
                }
                loading = false
            }
        } else if tab == "tools" {
            let snap = await engine.fetchToolsSnapshot(targetDeviceId: tid)
            if activeEndpoint.id == tid && activeTab == "tools" {
                toolsSnap = snap
                loading = false
            }
        } else {
            let snap = await engine.fetchDisplaySnapshot(targetDeviceId: tid)
            if activeEndpoint.id == tid && activeTab == "display" && nowMillisCompat() >= lockSliderUntilMs {
                displaySnap = snap
                loading = false
            }
        }
    }

    private func sendDisplaySimple(_ action: String, doneToast: String) {
        Task {
            let next = await engine.sendDisplayAction(targetDeviceId: activeEndpoint.id, action: DisplayPowerActionRequest(action: action))
            displaySnap = next
            showToast(next.ok ? doneToast : next.error)
        }
    }

    private func triggerPower(_ action: String) {
        Task {
            let next = await engine.sendDisplayAction(targetDeviceId: activeEndpoint.id, action: DisplayPowerActionRequest(action: action, delaySec: 5))
            displaySnap = next
            if !next.ok { showToast(next.error) }
            else if action == "sleep" { showToast("已发送睡眠指令") }
        }
    }

    private func throttledSend(ended: Bool, work: @escaping () async -> Void) {
        let now = nowMillisCompat()
        lockSliderUntilMs = now + (ended ? 450 : 1200)
        if ended || now - lastSentMs >= 45 {
            lastSentMs = now
            Task { await work() }
        }
    }

    private func showToast(_ text: String) {
        guard !text.isEmpty else { return }
        toastText = text
        Task {
            try? await Task.sleep(nanoseconds: 2_800_000_000)
            if toastText == text { toastText = "" }
        }
    }

    private func syncCountdownTimer(remainingSec: Int) {
        if remainingSec <= 0 {
            countdownTask?.cancel()
            countdownTask = nil
            return
        }
        guard countdownTask == nil else { return }
        countdownTask = Task {
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 1_000_000_000)
                if Task.isCancelled { break }
                if var snap = displaySnap, snap.pendingPowerRemainingSec > 0 {
                    snap.pendingPowerRemainingSec -= 1
                    if snap.pendingPowerRemainingSec <= 0 {
                        snap.pendingPowerAction = ""
                    }
                    displaySnap = snap
                    if snap.pendingPowerRemainingSec <= 0 { break }
                } else {
                    break
                }
            }
            countdownTask = nil
        }
    }

    private func nowMillisCompat() -> Int64 { Int64(Date().timeIntervalSince1970 * 1000) }
}

// MARK: - Native Remote Desktop Input Views (AppKit on macOS / UIKit on iOS)

#if os(macOS)
private struct MacRemoteInputOverlay: NSViewRepresentable {
    let displayIndex: UInt8
    let hostPlatform: String
    let onMouse: (UInt8, Double, Double, Int16, Int16) -> Void
    let onKey: (UInt8, UInt8, UInt16) -> Void

    func makeNSView(context: Context) -> MacRemoteInputNSView {
        let v = MacRemoteInputNSView()
        v.hostPlatform = hostPlatform
        v.onMouse = onMouse
        v.onKey = onKey
        return v
    }

    func updateNSView(_ nsView: MacRemoteInputNSView, context: Context) {
        nsView.hostPlatform = hostPlatform
        nsView.onMouse = onMouse
        nsView.onKey = onKey
    }
}

private final class MacRemoteInputNSView: NSView {
    var hostPlatform: String = "windows"
    var onMouse: ((UInt8, Double, Double, Int16, Int16) -> Void)?
    var onKey: ((UInt8, UInt8, UInt16) -> Void)?

    private var tracking: NSTrackingArea?
    private var lastMoveMs: Int64 = 0

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let t = tracking { removeTrackingArea(t) }
        let area = NSTrackingArea(rect: bounds, options: [.mouseMoved, .activeInKeyWindow, .inVisibleRect], owner: self, userInfo: nil)
        addTrackingArea(area)
        tracking = area
    }

    private func normPoint(_ event: NSEvent) -> (Double, Double)? {
        let w = bounds.width
        let h = bounds.height
        guard w > 4, h > 4 else { return nil }
        let pt = convert(event.locationInWindow, from: nil)
        let nx = max(0, min(1, Double(pt.x / w)))
        let ny = max(0, min(1, Double(pt.y / h)))
        return (nx, ny)
    }

    private func sendMoveThrottled(_ event: NSEvent) {
        let now = Int64(Date().timeIntervalSince1970 * 1000)
        guard now - lastMoveMs >= 20, let (nx, ny) = normPoint(event) else { return }
        lastMoveMs = now
        onMouse?(ScreenStreamConst.mouseMove, nx, ny, 0, 0)
    }

    override func mouseMoved(with event: NSEvent) { sendMoveThrottled(event) }
    override func mouseDragged(with event: NSEvent) { sendMoveThrottled(event) }
    override func rightMouseDragged(with event: NSEvent) { sendMoveThrottled(event) }
    override func otherMouseDragged(with event: NSEvent) { sendMoveThrottled(event) }

    override func mouseDown(with event: NSEvent) {
        window?.makeFirstResponder(self)
        guard let (nx, ny) = normPoint(event) else { return }
        onMouse?(ScreenStreamConst.mouseLeftDown, nx, ny, 0, 0)
    }

    override func mouseUp(with event: NSEvent) {
        guard let (nx, ny) = normPoint(event) else { return }
        onMouse?(ScreenStreamConst.mouseLeftUp, nx, ny, 0, 0)
    }

    override func rightMouseDown(with event: NSEvent) {
        window?.makeFirstResponder(self)
        guard let (nx, ny) = normPoint(event) else { return }
        onMouse?(ScreenStreamConst.mouseRightDown, nx, ny, 0, 0)
    }

    override func rightMouseUp(with event: NSEvent) {
        guard let (nx, ny) = normPoint(event) else { return }
        onMouse?(ScreenStreamConst.mouseRightUp, nx, ny, 0, 0)
    }

    override func otherMouseDown(with event: NSEvent) {
        window?.makeFirstResponder(self)
        guard let (nx, ny) = normPoint(event) else { return }
        onMouse?(ScreenStreamConst.mouseMiddleDown, nx, ny, 0, 0)
    }

    override func otherMouseUp(with event: NSEvent) {
        guard let (nx, ny) = normPoint(event) else { return }
        onMouse?(ScreenStreamConst.mouseMiddleUp, nx, ny, 0, 0)
    }

    override func scrollWheel(with event: NSEvent) {
        guard let (nx, ny) = normPoint(event) else { return }
        let rawY = event.hasPreciseScrollingDeltas ? event.scrollingDeltaY / 10.0 : event.scrollingDeltaY
        let rawX = event.hasPreciseScrollingDeltas ? event.scrollingDeltaX / 10.0 : event.scrollingDeltaX
        var dy = Int16(max(-10, min(10, Int(rawY.rounded()))))
        var dx = Int16(max(-10, min(10, Int(rawX.rounded()))))
        if dy == 0 && abs(event.scrollingDeltaY) > 0.1 { dy = event.scrollingDeltaY > 0 ? 1 : -1 }
        if dx == 0 && abs(event.scrollingDeltaX) > 0.1 { dx = event.scrollingDeltaX > 0 ? 1 : -1 }
        guard dy != 0 || dx != 0 else { return }
        onMouse?(ScreenStreamConst.mouseWheel, nx, ny, dy, dx)
    }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        guard window?.firstResponder === self else { return false }
        return dispatchKeyEvent(event)
    }

    override func keyDown(with event: NSEvent) {
        if !dispatchKeyEvent(event) {
            super.keyDown(with: event)
        }
    }

    private func dispatchKeyEvent(_ event: NSEvent) -> Bool {
        guard let canonical = Self.mapMacKeyCodeToCanonical(event.keyCode) else { return false }
        let f = event.modifierFlags
        var mods: UInt8 = 0
        if f.contains(.control) { mods |= ScreenStreamConst.modCtrl }
        if f.contains(.shift) { mods |= ScreenStreamConst.modShift }
        if f.contains(.option) { mods |= ScreenStreamConst.modAlt }
        if f.contains(.command) { mods |= ScreenStreamConst.modMeta }

        // Translate Cmd+C/V/Z/A to cross-OS semantic chords when controlling a Windows host.
        if hostPlatform.lowercased() == "windows" && f.contains(.command) && !f.contains(.control) && !f.contains(.option) && !f.contains(.shift) {
            let semantic: UInt16?
            switch canonical {
            case 67: semantic = ScreenStreamConst.keyCopy
            case 86: semantic = ScreenStreamConst.keyPaste
            case 90: semantic = ScreenStreamConst.keyUndo
            case 65: semantic = ScreenStreamConst.keySelectAll
            default: semantic = nil
            }
            if let s = semantic {
                onKey?(ScreenStreamConst.keyTap, 0, s)
                return true
            }
        }

        onKey?(ScreenStreamConst.keyTap, mods, canonical)
        return true
    }

    private static func mapMacKeyCodeToCanonical(_ kc: UInt16) -> UInt16? {
        switch kc {
        case 53: return ScreenStreamConst.keyEscape
        case 36, 76: return ScreenStreamConst.keyReturn
        case 48: return ScreenStreamConst.keyTab
        case 51: return ScreenStreamConst.keyBackspace
        case 117: return ScreenStreamConst.keyDelete
        case 114: return ScreenStreamConst.keyInsert
        case 49: return ScreenStreamConst.keySpace
        case 123: return ScreenStreamConst.keyLeft
        case 124: return ScreenStreamConst.keyRight
        case 126: return ScreenStreamConst.keyUpKey
        case 125: return ScreenStreamConst.keyDownKey
        case 115: return ScreenStreamConst.keyHome
        case 119: return ScreenStreamConst.keyEnd
        case 116: return ScreenStreamConst.keyPageUp
        case 121: return ScreenStreamConst.keyPageDown
        case 27: return ScreenStreamConst.keyMinus
        case 24: return ScreenStreamConst.keyEqual
        case 33: return ScreenStreamConst.keyLeftBracket
        case 30: return ScreenStreamConst.keyRightBracket
        case 42: return ScreenStreamConst.keyBackslash
        case 41: return ScreenStreamConst.keySemicolon
        case 39: return ScreenStreamConst.keyQuote
        case 50: return ScreenStreamConst.keyGrave
        case 43: return ScreenStreamConst.keyComma
        case 47: return ScreenStreamConst.keyPeriod
        case 44: return ScreenStreamConst.keySlash
        case 122: return 30; case 120: return 31; case 99: return 32; case 118: return 33
        case 96: return 34; case 97: return 35; case 98: return 36; case 100: return 37
        case 101: return 38; case 109: return 39; case 103: return 40; case 111: return 41
        case 29: return 48; case 18: return 49; case 19: return 50; case 20: return 51; case 21: return 52
        case 23: return 53; case 22: return 54; case 26: return 55; case 28: return 56; case 25: return 57
        case 0: return 65; case 11: return 66; case 8: return 67; case 2: return 68; case 14: return 69
        case 3: return 70; case 5: return 71; case 4: return 72; case 34: return 73; case 38: return 74
        case 40: return 75; case 37: return 76; case 46: return 77; case 45: return 78; case 31: return 79
        case 35: return 80; case 12: return 81; case 15: return 82; case 1: return 83; case 17: return 84
        case 32: return 85; case 9: return 86; case 13: return 87; case 7: return 88; case 16: return 89; case 6: return 90
        default: return nil
        }
    }
}
#else
private final class ExclusivePanGestureRecognizer: UIPanGestureRecognizer {
    override func canPrevent(_ preventedGestureRecognizer: UIGestureRecognizer) -> Bool { true }
    override func canBePrevented(by preventingGestureRecognizer: UIGestureRecognizer) -> Bool { false }
}

private struct IOSRemoteTouchOverlay: UIViewRepresentable {
    let trackpadMode: Bool
    @Binding var cursorNormX: Double
    @Binding var cursorNormY: Double
    let onMouse: (UInt8, Double, Double, Int16, Int16) -> Void

    func makeCoordinator() -> Coordinator { Coordinator(parent: self) }

    func makeUIView(context: Context) -> UIView {
        let v = UIView()
        v.backgroundColor = .clear
        v.isMultipleTouchEnabled = true

        let singlePan = ExclusivePanGestureRecognizer(target: context.coordinator, action: #selector(Coordinator.handleSinglePan(_:)))
        singlePan.minimumNumberOfTouches = 1
        singlePan.maximumNumberOfTouches = 1

        let scrollPan = ExclusivePanGestureRecognizer(target: context.coordinator, action: #selector(Coordinator.handleTwoFingerScroll(_:)))
        scrollPan.minimumNumberOfTouches = 2
        scrollPan.maximumNumberOfTouches = 2

        let singleTap = UITapGestureRecognizer(target: context.coordinator, action: #selector(Coordinator.handleSingleTap(_:)))
        singleTap.numberOfTouchesRequired = 1

        let twoTap = UITapGestureRecognizer(target: context.coordinator, action: #selector(Coordinator.handleTwoFingerTap(_:)))
        twoTap.numberOfTouchesRequired = 2

        v.addGestureRecognizer(singlePan)
        v.addGestureRecognizer(scrollPan)
        v.addGestureRecognizer(singleTap)
        v.addGestureRecognizer(twoTap)
        return v
    }

    func updateUIView(_ uiView: UIView, context: Context) {
        context.coordinator.parent = self
    }

    @MainActor
    final class Coordinator: NSObject {
        var parent: IOSRemoteTouchOverlay
        private var dragStartX: Double = 0.5
        private var dragStartY: Double = 0.5
        private var lastScrollY: CGFloat = 0
        private var lastMoveMs: Int64 = 0

        init(parent: IOSRemoteTouchOverlay) { self.parent = parent }

        @objc func handleSingleTap(_ g: UITapGestureRecognizer) {
            guard let v = g.view, v.bounds.width > 4, v.bounds.height > 4 else { return }
            let nx: Double
            let ny: Double
            if parent.trackpadMode {
                nx = parent.cursorNormX
                ny = parent.cursorNormY
            } else {
                let loc = g.location(in: v)
                nx = max(0, min(1, Double(loc.x / v.bounds.width)))
                ny = max(0, min(1, Double(loc.y / v.bounds.height)))
                parent.cursorNormX = nx
                parent.cursorNormY = ny
            }
            parent.onMouse(ScreenStreamConst.mouseLeftDown, nx, ny, 0, 0)
            parent.onMouse(ScreenStreamConst.mouseLeftUp, nx, ny, 0, 0)
        }

        @objc func handleTwoFingerTap(_ g: UITapGestureRecognizer) {
            let nx = parent.cursorNormX
            let ny = parent.cursorNormY
            parent.onMouse(ScreenStreamConst.mouseRightDown, nx, ny, 0, 0)
            parent.onMouse(ScreenStreamConst.mouseRightUp, nx, ny, 0, 0)
        }

        @objc func handleSinglePan(_ g: UIPanGestureRecognizer) {
            guard let v = g.view, v.bounds.width > 4, v.bounds.height > 4 else { return }
            let w = Double(v.bounds.width)
            let h = Double(v.bounds.height)

            switch g.state {
            case .began:
                // Capture start position ONCE at gesture begin -> linear 1:1 tracking with zero quadratic jump!
                dragStartX = parent.cursorNormX
                dragStartY = parent.cursorNormY
                if !parent.trackpadMode {
                    let loc = g.location(in: v)
                    let nx = max(0, min(1, Double(loc.x) / w))
                    let ny = max(0, min(1, Double(loc.y) / h))
                    parent.cursorNormX = nx
                    parent.cursorNormY = ny
                    parent.onMouse(ScreenStreamConst.mouseLeftDown, nx, ny, 0, 0)
                }
            case .changed:
                let nx: Double
                let ny: Double
                if parent.trackpadMode {
                    let tr = g.translation(in: v)
                    nx = max(0, min(1, dragStartX + Double(tr.x) / w * 1.4))
                    ny = max(0, min(1, dragStartY + Double(tr.y) / h * 1.4))
                } else {
                    let loc = g.location(in: v)
                    nx = max(0, min(1, Double(loc.x) / w))
                    ny = max(0, min(1, Double(loc.y) / h))
                }
                parent.cursorNormX = nx
                parent.cursorNormY = ny
                let now = Int64(Date().timeIntervalSince1970 * 1000)
                if now - lastMoveMs >= 20 {
                    lastMoveMs = now
                    parent.onMouse(ScreenStreamConst.mouseMove, nx, ny, 0, 0)
                }
            case .ended, .cancelled:
                if !parent.trackpadMode {
                    parent.onMouse(ScreenStreamConst.mouseLeftUp, parent.cursorNormX, parent.cursorNormY, 0, 0)
                }
            default:
                break
            }
        }

        @objc func handleTwoFingerScroll(_ g: UIPanGestureRecognizer) {
            guard let v = g.view else { return }
            let tr = g.translation(in: v)
            if g.state == .began {
                lastScrollY = 0
                return
            }
            let dy = tr.y - lastScrollY
            if abs(dy) >= 18 {
                let steps = Int16(max(-6, min(6, Int((dy / 18.0).rounded()))))
                if steps != 0 {
                    lastScrollY = tr.y
                    parent.onMouse(ScreenStreamConst.mouseWheel, parent.cursorNormX, parent.cursorNormY, steps, 0)
                }
            }
        }
    }
}
#endif

// MARK: - macOS Menu Bar Quick Control Popover (Click top status bar icon)

#if os(macOS)
struct MenuBarQuickPopoverView: View {
    @ObservedObject var engine: SyncEngine
    let onOpenMain: () -> Void
    let onOpenHub: (String) -> Void
    let onQuit: () -> Void

    @State private var targetId = ""
    @State private var audioSnap = AudioSnapshot()
    @State private var displaySnap = DisplayPowerSnapshot()
    @State private var statusLine = "按需刷新 · 关闭即零占用"
    @State private var lastSentMs: Int64 = 0

    private var endpoints: [HubEndpoint] {
        let me = HubEndpoint(
            id: engine.deviceId, name: engine.deviceName, platform: "本机",
            isMobile: false, isLocal: true, address: "本机",
            primary: engine.localPlayer, others: engine.localSources
        )
        let peers = engine.nearbyPeers.map {
            HubEndpoint(
                id: $0.id, name: $0.alias, platform: $0.platform.displayName,
                isMobile: $0.platform == .ios || $0.platform == .android,
                isLocal: false, address: $0.ip, primary: $0.player, others: $0.sources
            )
        }
        return [me] + peers
    }

    private var current: HubEndpoint {
        endpoints.first { $0.id == targetId } ?? endpoints[0]
    }

    private var currentTrack: PlayerState {
        current.others.first(where: \.isPlaying) ?? current.primary
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text("声屿 · 快捷控制").font(.headline)
                    Text(statusLine).font(.caption2).foregroundStyle(HubPalette.inkSecondary).lineLimit(1)
                }
                Spacer()
                Button {
                    onOpenHub(current.id)
                } label: {
                    Text("完整中控台")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(HubPalette.amber)
                        .padding(.horizontal, 10).frame(minHeight: 32)
                }
                .buttonStyle(HubExactButtonStyle(fill: HubPalette.amberSoft, border: HubPalette.amber, cornerRadius: 9))
                .help("打开完整聚合中控台（音频混音、任务管理、多屏亮度与电源）")
            }

            // Device pills
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 6) {
                    ForEach(endpoints) { ep in
                        let sel = ep.id == current.id
                        Button {
                            targetId = ep.id
                            Task { await loadQuickState() }
                        } label: {
                            Text(ep.isLocal ? "本机" : ep.name)
                                .font(.caption.weight(sel ? .semibold : .regular))
                                .foregroundStyle(sel ? HubPalette.amber : HubPalette.inkSecondary)
                                .padding(.horizontal, 11).frame(minHeight: 32)
                        }
                        .buttonStyle(HubExactButtonStyle(
                            fill: sel ? HubPalette.amberSoft : HubPalette.bgCard,
                            border: sel ? HubPalette.amber : HubPalette.hairline,
                            cornerRadius: 9
                        ))
                    }
                }
            }

            // Mini Media Bar
            VStack(alignment: .leading, spacing: 8) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(currentTrack.title.isEmpty ? (currentTrack.hasMedia ? currentTrack.appName : "暂无播放中的媒体") : currentTrack.title)
                        .font(.subheadline.weight(.semibold)).lineLimit(1)
                    Text("\(current.name) · \(currentTrack.appName.isEmpty ? "系统媒体" : currentTrack.appName)")
                        .font(.caption2).foregroundStyle(HubPalette.inkSecondary).lineLimit(1)
                }
                HStack(spacing: 8) {
                    miniTransport(symbol: "backward.end.fill", tip: "上一首") {
                        sendMedia("prev")
                    }
                    Button {
                        sendMedia(currentTrack.isPlaying ? "pause" : "play")
                    } label: {
                        Image(systemName: currentTrack.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 14, weight: .bold))
                            .foregroundStyle(HubPalette.amber)
                            .frame(maxWidth: .infinity, minHeight: 38)
                    }
                    .buttonStyle(HubExactButtonStyle(fill: HubPalette.amberSoft, border: HubPalette.amber, cornerRadius: 10))
                    .help(currentTrack.isPlaying ? "暂停当前播放" : "继续播放")

                    miniTransport(symbol: "forward.end.fill", tip: "下一首") {
                        sendMedia("next")
                    }
                }
            }
            .padding(12)
            .background(HubPalette.bgCard, in: RoundedRectangle(cornerRadius: 13, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 13, style: .continuous).stroke(HubPalette.hairline))

            // Master Volume Bar
            HStack(spacing: 8) {
                Button {
                    Task {
                        audioSnap = await engine.sendAudioAction(targetDeviceId: current.id, action: AudioActionRequest(action: "setMasterMute", muted: !audioSnap.masterMuted))
                    }
                } label: {
                    Image(systemName: audioSnap.masterMuted ? "speaker.slash.fill" : "speaker.wave.2.fill")
                        .foregroundStyle(audioSnap.masterMuted ? HubPalette.danger : HubPalette.inkPrimary)
                        .frame(width: 38, height: 38)
                }
                .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgDeep, cornerRadius: 10))
                .help(audioSnap.masterMuted ? "取消静音" : "一键静音")

                HubTactileSlider(value: audioSnap.masterVolume, tint: audioSnap.masterMuted ? HubPalette.inkMuted : HubPalette.amber) { val, ended in
                    audioSnap.masterVolume = val
                    let now = nowMillis()
                    if ended || now - lastSentMs >= 45 {
                        lastSentMs = now
                        Task { _ = await engine.sendAudioAction(targetDeviceId: current.id, action: AudioActionRequest(action: "setMasterVolume", value: val)) }
                    }
                }
                .disabled(!audioSnap.supported)

                Text(audioSnap.supported ? "\(Int((audioSnap.masterVolume * 100).rounded()))%" : "--")
                    .font(.caption.bold().monospacedDigit())
                    .foregroundStyle(HubPalette.amber)
                    .frame(width: 38, alignment: .trailing)
            }
            .padding(.horizontal, 10).padding(.vertical, 6)
            .background(HubPalette.bgCard, in: RoundedRectangle(cornerRadius: 13, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 13, style: .continuous).stroke(HubPalette.hairline))

            // 2x2 Quick Actions
            let cols = [GridItem(.flexible(), spacing: 8), GridItem(.flexible(), spacing: 8)]
            LazyVGrid(columns: cols, spacing: 8) {
                quickTile(icon: "moon.fill", title: "熄灭屏幕", sub: "立即关闭显示器", active: false) {
                    Task {
                        _ = await engine.sendDisplayAction(targetDeviceId: current.id, action: DisplayPowerActionRequest(action: "displayOff"))
                        statusLine = "已发送息屏指令"
                    }
                }
                quickTile(icon: "bolt.shield.fill", title: displaySnap.keepAwake ? "常亮已开" : "防休眠", sub: displaySnap.keepAwake ? "点击恢复默认" : "阻止自动息屏", active: displaySnap.keepAwake) {
                    Task {
                        displaySnap = await engine.sendDisplayAction(targetDeviceId: current.id, action: DisplayPowerActionRequest(action: "setKeepAwake", enabled: !displaySnap.keepAwake))
                        statusLine = displaySnap.keepAwake ? "已开启防休眠常亮" : "已关闭防休眠"
                    }
                }
                quickTile(icon: "lock.fill", title: "锁定屏幕", sub: "立即锁屏保护", active: false) {
                    Task {
                        _ = await engine.sendDisplayAction(targetDeviceId: current.id, action: DisplayPowerActionRequest(action: "lock"))
                        statusLine = "已锁定目标屏幕"
                    }
                }
                quickTile(icon: "sun.max.fill", title: "唤醒屏幕", sub: "点亮目标屏幕", active: false) {
                    Task {
                        _ = await engine.sendDisplayAction(targetDeviceId: current.id, action: DisplayPowerActionRequest(action: "displayWake"))
                        statusLine = "已发送唤醒指令"
                    }
                }
            }

            // Footer
            HStack(spacing: 8) {
                Button(action: onOpenMain) {
                    Text("打开声屿主窗口")
                        .font(.caption.weight(.semibold))
                        .frame(maxWidth: .infinity, minHeight: 36)
                }
                .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgCard, cornerRadius: 10))
                .help("展开完整海岸主窗口")

                Button(action: onQuit) {
                    Text("退出")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(Color(red: 1, green: 0.78, blue: 0.78))
                        .padding(.horizontal, 14).frame(minHeight: 36)
                }
                .buttonStyle(HubExactButtonStyle(fill: HubPalette.dangerSoft, border: HubPalette.danger.opacity(0.45), cornerRadius: 10))
                .help("彻底退出声屿")
            }
        }
        .padding(14)
        .frame(width: 356)
        .background(HubPalette.bgSurface)
        .foregroundStyle(HubPalette.inkPrimary)
        .preferredColorScheme(.dark)
        .onAppear {
            if targetId.isEmpty { targetId = engine.deviceId }
            Task { await loadQuickState() }
        }
        .onDisappear {
            let released = current.id
            Task { await engine.releaseLease(targetDeviceId: released) }
        }
    }

    private func miniTransport(symbol: String, tip: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 13, weight: .semibold))
                .frame(maxWidth: .infinity, minHeight: 38)
        }
        .buttonStyle(HubExactButtonStyle(fill: HubPalette.bgDeep, cornerRadius: 10))
        .help(tip)
    }

    private func quickTile(icon: String, title: String, sub: String, active: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 8) {
                Image(systemName: icon)
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundStyle(active ? HubPalette.amber : HubPalette.inkPrimary)
                    .frame(width: 22)
                VStack(alignment: .leading, spacing: 2) {
                    Text(title).font(.caption.weight(.semibold)).lineLimit(1)
                    Text(sub).font(.caption2).foregroundStyle(HubPalette.inkSecondary).lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 10).frame(maxWidth: .infinity, minHeight: 48, alignment: .leading)
        }
        .buttonStyle(HubExactButtonStyle(
            fill: active ? HubPalette.amberSoft : HubPalette.bgCard,
            border: active ? HubPalette.amber : HubPalette.hairline,
            cornerRadius: 11
        ))
        .help("\(title)：\(sub)")
    }

    private func sendMedia(_ action: String) {
        engine.sendCommand(to: current.id, action: action, position: 0, sourceId: currentTrack.sourceId ?? currentTrack.effectiveSourceId)
    }

    private func loadQuickState() async {
        let tid = current.id
        await engine.renewLease(targetDeviceId: tid, topics: ["audio", "display"])
        async let a = engine.fetchAudioSnapshot(targetDeviceId: tid)
        async let d = engine.fetchDisplaySnapshot(targetDeviceId: tid)
        let (aRes, dRes) = await (a, d)
        if current.id == tid {
            audioSnap = aRes
            displaySnap = dRes
        }
    }
}
#endif
