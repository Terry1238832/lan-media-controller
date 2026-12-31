import SwiftUI

#if os(iOS)
typealias IsleEngine = MediaRemoteBridge
typealias Track = IOSPlayerState
#else
typealias IsleEngine = SyncEngine
typealias Track = PlayerState
#endif

private extension View {
    @ViewBuilder func isleMenu() -> some View {
        #if os(macOS)
        self.menuStyle(.borderlessButton).menuIndicator(.hidden)
        #else
        self.menuIndicator(.hidden)
        #endif
    }
}

private struct Endpoint: Identifiable {
    let id: String
    let name: String
    let platform: String
    let primary: Track
    let others: [Track]

    var tracks: [Track] {
        var seen = Set<String>()
        return ([primary] + others).filter {
            ($0.hasMedia || !$0.appName.isEmpty) && seen.insert($0.effectiveSourceId).inserted
        }
    }
}

struct SoundIsle: View {
    @ObservedObject var engine: IsleEngine
    let active: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @StateObject private var audio = IsleAudio()
    @AppStorage("coast") private var coast = 0
    @AppStorage("still") private var still = false
    @State private var device = ""
    @State private var source = ""
    @State private var preview: Double?
    #if os(iOS)
    @State private var choosingScene = false
    #endif
    @State private var settings = false
    @State private var controlHub = false
    @State private var hubTargetDevice = ""
    @State private var focus = false
    @State private var sleep: Task<Void, Never>?
    @State private var deadline: Date?

    private var scene: Seascape { Seascape(rawValue: coast) ?? .amber }
    private var devices: [Endpoint] {
        #if os(iOS)
        let sources: [Track] = []
        #else
        let sources = engine.localSources
        #endif
        let local = Endpoint(id: engine.deviceId, name: engine.deviceName, platform: "本机",
                             primary: engine.localPlayer, others: sources)
        return [local] + engine.nearbyPeers.map {
            Endpoint(id: $0.id, name: $0.alias, platform: $0.platform.displayName, primary: $0.player, others: $0.sources)
        }
    }
    private var target: Endpoint? { devices.first { $0.id == (device.isEmpty ? engine.deviceId : device) } }
    private var track: Track? {
        guard let target else { return nil }
        if source.isEmpty || source == "@system" { return target.primary }
        return target.tracks.first { $0.effectiveSourceId == source }
    }
    private var local: Bool {
        target?.id == engine.deviceId && (source == "@isle" ||
            (source.isEmpty && target?.tracks.isEmpty == true))
    }
    private var available: Bool { local || track != nil }
    private var playing: Bool { local ? audio.playing : track?.isPlaying == true }
    private var duration: Double {
        let value = local ? audio.duration : track?.duration ?? 0
        return value.isFinite && value > 0 && value < 1e10 ? value : 0
    }
    private var elapsed: Double {
        if let preview { return preview * duration }
        let seconds = local ? audio.position : track?.livePosition(nowMs: engine.uiTick) ?? 0
        return seconds.isFinite && seconds >= 0 && seconds < 1e10 ? seconds : 0
    }
    private var ratio: Double { duration > 0 ? min(1, elapsed / duration) : 0 }
    private var title: String {
        if local { return scene.name }
        guard let track else { return target == nil ? "设备已离线" : "音源已断开" }
        return track.title.isEmpty ? (track.hasMedia ? track.appName : "等待播放") : track.title
    }
    private var artist: String {
        if local { return scene.artist }
        guard let track else { return "请重新选择设备或音源" }
        return track.artist.isEmpty ? (track.appName.isEmpty ? "请在设备上打开播放器" : track.appName) : track.artist
    }

    var body: some View {
        GeometryReader { geo in
            let h = geo.size.height
            let w = geo.size.width
            let compact = h < 470
            let wide = w >= 730 && h >= 470
            let edge = min(60, max(17, w * 0.052))
            let top = geo.safeAreaInsets.top
            let reserved: CGFloat = compact ? 128 : (wide ? 250 : 306)
            let skyHeight = focus ? h + top + geo.safeAreaInsets.bottom :
                min(h + top + geo.safeAreaInsets.bottom, max((h + top) * 0.68, (h + top - reserved) / 0.59))
            ZStack(alignment: .top) {
                Color.night
                    .frame(width: w, height: h)
                    .overlay(alignment: .top) {
                        Coast(scene: scene, ratio: ratio, animated: active && !still && !reduceMotion && !settings && !controlHub,
                              seekable: duration > 0, focus: focus, seek: scrub)
                            .frame(width: w, height: skyHeight).offset(y: -top)
                    }
                if focus {
                    VStack {
                        HStack {
                            Spacer()
                            icon("arrow.down.right.and.arrow.up.left", "退出沉浸模式") { focus = false }
                        }
                        Spacer()
                        Text(title).font(.title3.bold()).lineLimit(1)
                        Text(artist).font(.subheadline).opacity(0.8).lineLimit(1)
                    }.padding(20)
                } else {
                    VStack(spacing: 0) {
                        header(compact)
                        Spacer(minLength: 0)
                        if compact {
                            HStack(spacing: 12) {
                                details(true, wide: false)
                                transport(true).frame(width: min(310, w * 0.47))
                            }
                            timeline
                        } else {
                            details(false, wide: wide)
                            timeline.padding(.top, wide ? 5 : 10)
                            if wide {
                                HStack {
                                    deviceMenu
                                    Spacer()
                                    options
                                }.overlay { transport(false).frame(width: 320) }.frame(height: 72)
                            } else {
                                transport(false).frame(maxWidth: 390).padding(.vertical, 6)
                                HStack { deviceMenu; Spacer(); options }
                            }
                        }
                    }
                    .padding(.horizontal, edge)
                    .padding(.top, compact ? 0 : 9)
                    .padding(.bottom, compact ? 2 : (wide ? 24 : 12))
                    .frame(width: w, height: h)
                }
            }
            .frame(width: w, height: h, alignment: .top)
            #if os(iOS)
            .accessibilityHidden(choosingScene)
            .overlay {
                ZStack(alignment: .topTrailing) {
                    if choosingScene {
                        Color.clear.ignoresSafeArea().contentShape(Rectangle())
                            .onTapGesture { choosingScene = false }
                            .accessibilityHidden(true)
                        sceneChoices
                            .padding(.top, compact ? 48 : 57)
                            .padding(.trailing, edge + 44)
                            .transition(.opacity.combined(with: .scale(scale: 0.96, anchor: .topTrailing)))
                    }
                }
                .animation(reduceMotion ? nil : .easeOut(duration: 0.14), value: choosingScene)
            }
            .onChange(of: active) { if !$0 { choosingScene = false } }
            #endif
        }
        .background(Color.night.ignoresSafeArea())
        .foregroundStyle(Color.shell).tint(scene.tint)
        .buttonStyle(.plain).preferredColorScheme(.dark)
        .onAppear { audio.select(scene) }
        .onChange(of: coast) { _ in audio.select(scene); preview = nil }
        .onChange(of: track?.title) { _ in preview = nil }
        .sheet(isPresented: $settings) {
            IsleSettings(engine: engine, audio: audio, still: $still)
                .preferredColorScheme(.dark).tint(scene.tint)
        }
        .sheet(isPresented: $controlHub) {
            ControlHubSheet(engine: engine, initialDeviceId: hubTargetDevice)
                .preferredColorScheme(.dark).tint(scene.tint)
        }
        .onReceive(NotificationCenter.default.publisher(for: Notification.Name("SoundIsleOpenControlHub"))) { note in
            if let devId = note.object as? String {
                hubTargetDevice = devId
            } else {
                hubTargetDevice = target?.id ?? engine.deviceId
            }
            settings = false
            controlHub = true
        }
        .alert("无法播放声景", isPresented: $audio.failed) { Button("好") {} }
    }

    private func icon(_ symbol: String, _ label: String, _ action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 19)).frame(width: 44, height: 44)
                .contentShape(Rectangle())
        }.accessibilityLabel(Text(label))
    }

    private func header(_ compact: Bool) -> some View {
        HStack(spacing: 0) {
            IsleLogo().shadow(color: .night.opacity(0.55), radius: 6)
            Text("声屿").font(.system(size: 23, weight: .bold)).padding(.leading, 8)
                .shadow(color: .night.opacity(0.55), radius: 6)
            Spacer()
            if compact { deviceMenu; options }
            Button {
                hubTargetDevice = target?.id ?? engine.deviceId
                controlHub = true
            } label: {
                HStack(spacing: 5) {
                    Image(systemName: "slider.horizontal.3").font(.system(size: 16, weight: .semibold)).foregroundStyle(scene.tint)
                    if !compact {
                        Text("中控台").font(.subheadline.weight(.semibold)).lineLimit(1)
                    }
                }
                .padding(.horizontal, compact ? 10 : 11)
                .frame(minWidth: 44, minHeight: 44)
                .contentShape(Rectangle())
            }
            .shadow(color: .night.opacity(0.55), radius: 6)
            .accessibilityLabel("聚合中控台")
            .help("打开聚合中控台：音频混音、任务管理、屏幕电源、远程桌面与效率工具")
            .padding(.trailing, 4)
            #if os(iOS)
            // Keep the trigger in the scene. A lifted menu preview can leave a
            // rectangular shadow around its entire hit area after dismissal.
            Button { choosingScene.toggle() } label: {
                sceneLabel.frame(height: 44).contentShape(Rectangle())
            }
            .accessibilityLabel("切换海景")
            .accessibilityValue(scene.name)
            .accessibilityIdentifier("scene-picker")
            #else
            Menu {
                ForEach(Seascape.allCases) { item in
                    Button { coast = item.id } label: {
                        Label(item.name, systemImage: item == scene ? "checkmark" : "mountain.2")
                    }
                }
            } label: {
                sceneLabel.frame(height: 44)
            }.isleMenu().fixedSize()
            #endif
            icon("gearshape", "设置") { settings = true }
        }
    }

    private var sceneLabel: some View {
        HStack(spacing: 6) {
            Image(systemName: "mountain.2")
            Text(scene.name).font(.subheadline).lineLimit(1)
            Image(systemName: "chevron.down").font(.caption2)
        }
        .shadow(color: .night.opacity(0.55), radius: 6)
    }

    #if os(iOS)
    private var sceneChoices: some View {
        VStack(spacing: 0) {
            ForEach(Seascape.allCases) { item in
                if item != .amber { Divider().padding(.leading, 43) }
                Button {
                    coast = item.id
                    choosingScene = false
                } label: {
                    HStack(spacing: 10) {
                        Image(systemName: item.symbol).frame(width: 24).foregroundStyle(item.tint)
                        Text(item.name).font(.subheadline.weight(.medium)).lineLimit(1)
                        Spacer(minLength: 8)
                        if item == scene {
                            Image(systemName: "checkmark").font(.caption.bold()).foregroundStyle(item.tint)
                        }
                    }
                    .padding(.horizontal, 12)
                    .frame(minHeight: 48)
                    .contentShape(Rectangle())
                }
                .accessibilityIdentifier("scene-\(item.file)")
                .accessibilityAddTraits(item == scene ? .isSelected : [])
            }
        }
        .padding(.vertical, 4)
        .frame(width: 190)
        .dynamicTypeSize(...DynamicTypeSize.xxxLarge)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 18, style: .continuous))
        .overlay { RoundedRectangle(cornerRadius: 18, style: .continuous).stroke(.white.opacity(0.15)).allowsHitTesting(false) }
        .accessibilityElement(children: .contain)
        .accessibilityAddTraits(.isModal)
        .accessibilityAction(.escape) { choosingScene = false }
    }
    #endif

    private var deviceLabel: String {
        guard let target else { return "重新连接" }
        if target.id == engine.deviceId { return "本机" }
        return target.name.count > 10 ? String(target.name.prefix(9)) + "…" : target.name
    }

    private var deviceMenu: some View {
        Menu {
            ForEach(devices) { item in
                Button {
                    select(item.id, "")
                } label: {
                    Label("\(item.name) · \(item.platform)", systemImage: item.id == target?.id ? "checkmark" : "speaker.wave.2")
                }
            }
            Divider()
            Button(engine.isScanning ? "正在搜索…" : "搜索附近设备") { engine.scanNearbyDevices() }
            Button("手动连接…") { settings = true }
        } label: {
            HStack(spacing: 7) {
                Image(systemName: "hifispeaker.2")
                Text(deviceLabel).font(.subheadline.weight(.semibold)).lineLimit(1).truncationMode(.tail)
                Image(systemName: "chevron.down").font(.caption2)
            }.frame(maxWidth: 158, minHeight: 44, alignment: .leading)
        }.isleMenu().frame(maxWidth: 158, alignment: .leading).clipped()
    }

    private var options: some View {
        HStack(spacing: 2) {
            Menu {
                ForEach([15, 30, 45, 60], id: \.self) { minutes in
                    Button("\(minutes) 分钟后暂停") { schedule(minutes) }
                }
                if deadline != nil { Button("取消定时") { schedule(0) } }
            } label: {
                HStack(spacing: 4) {
                    if let deadline {
                        Text("\(max(1, Int(ceil(deadline.timeIntervalSinceNow / 60))))′").font(.caption)
                    }
                    Image(systemName: "timer").font(.system(size: 19))
                }.frame(minWidth: 44, minHeight: 44)
            }.isleMenu().fixedSize()
                .accessibilityLabel("定时暂停").disabled(!available && deadline == nil)
            icon("arrow.up.left.and.arrow.down.right", "沉浸模式") { focus = true }
        }
    }

    private var sourceMenu: some View {
        Menu {
            if let target {
                Button("跟随系统播放器") { select(target.id, "@system") }
                ForEach(target.tracks, id: \.effectiveSourceId) { item in
                    Button(item.appName.isEmpty ? item.title : item.appName) { select(target.id, item.effectiveSourceId) }
                }
                if target.id == engine.deviceId {
                    Divider()
                    Button("声屿 · 本地声景") { select(target.id, "@isle") }
                }
            }
        } label: {
            HStack(spacing: 5) {
                Text(local ? "本地声景" : (track?.appName.isEmpty == false ? track?.appName ?? "" : "系统播放器")).lineLimit(1)
                Image(systemName: "chevron.down").font(.caption2)
            }.frame(minHeight: 36)
        }.isleMenu().frame(maxWidth: 160, alignment: .leading).clipped()
    }

    private func details(_ compact: Bool, wide: Bool) -> some View {
        VStack(alignment: .leading, spacing: compact ? 0 : 5) {
            HStack(spacing: 9) {
                Image(systemName: "waveform")
                Text(available ? (playing ? "正在播放" : (elapsed > 0 ? "已暂停" : "准备播放")) : "未连接")
                Text("·").opacity(0.6)
                sourceMenu.foregroundStyle(Color.shell)
            }.font(.subheadline.weight(.semibold)).foregroundStyle(scene.tint)
            Text(title).font(.system(size: compact ? 23 : (wide ? 46 : 36), weight: .bold))
                .lineLimit(1).minimumScaleFactor(0.65)
                .shadow(color: .night, radius: 9)
            if !compact { Text(artist).font(.body).opacity(0.81).lineLimit(1).shadow(color: .night, radius: 9) }
        }.frame(maxWidth: .infinity, alignment: .leading)
    }

    private var timeline: some View {
        HStack(spacing: 12) {
            Text(clock(elapsed))
            GeometryReader { g in
                let x = g.size.width * ratio
                ZStack(alignment: .leading) {
                    Capsule().fill(.white.opacity(0.24)).frame(height: 4)
                    Capsule().fill(scene.tint).frame(width: x, height: 4)
                    Circle().fill(scene.tint).overlay(Circle().stroke(.white, lineWidth: 1.6))
                        .frame(width: 13, height: 13).offset(x: x - 6.5)
                }.frame(height: 44).contentShape(Rectangle())
                    .gesture(DragGesture(minimumDistance: 0)
                        .onChanged { scrub($0.location.x / max(1, g.size.width), false) }
                        .onEnded { scrub($0.location.x / max(1, g.size.width), true) })
            }
            .frame(height: 44).disabled(duration <= 0)
            .accessibilityElement().accessibilityLabel("播放进度").accessibilityValue(clock(elapsed))
            .accessibilityAdjustableAction { scrub(ratio + ($0 == .increment ? 0.05 : -0.05), true) }
            Text(duration > 0 ? clock(duration) : "--:--")
        }.font(.system(size: 13, design: .monospaced))
    }

    private func clock(_ seconds: Double) -> String {
        let t = Int(seconds)
        return t >= 3600 ? String(format: "%d:%02d:%02d", t / 3600, t / 60 % 60, t % 60)
                         : String(format: "%02d:%02d", t / 60, t % 60)
    }

    private func transport(_ small: Bool) -> some View {
        HStack(spacing: 0) {
            icon("gobackward.15", "后退 15 秒") { command("seek", elapsed - 15) }.disabled(duration <= 0)
            Spacer(minLength: 0)
            icon("backward.end.fill", "上一首") { command("prev") }
            Spacer(minLength: 0)
            Button { command(playing ? "pause" : "play") } label: {
                Image(systemName: playing ? "pause.fill" : "play.fill")
                    .font(.system(size: small ? 20 : 25)).foregroundStyle(Color.night)
                    .frame(width: small ? 52 : 66, height: small ? 52 : 66)
                    .background(Color.shell, in: Circle())
            }.accessibilityLabel(playing ? "暂停" : "播放")
            Spacer(minLength: 0)
            icon("forward.end.fill", "下一首") { command("next") }
            Spacer(minLength: 0)
            icon("goforward.15", "前进 15 秒") { command("seek", elapsed + 15) }.disabled(duration <= 0)
        }.disabled(!available).opacity(available ? 1 : 0.4)
    }

    private func select(_ id: String, _ key: String) {
        audio.pause()
        schedule(0)
        preview = nil
        device = id
        source = key
    }

    private func scrub(_ fraction: Double, _ ended: Bool) {
        guard duration > 0 else { preview = nil; return }
        let progress = min(1, max(0, fraction))
        preview = ended ? nil : progress
        if ended { command("seek", progress * duration) }
    }

    private func command(_ action: String, _ position: Double = 0) {
        let seconds = min(duration, max(0, position))
        if local {
            source = "@isle"
            switch action {
            case "play": audio.play()
            case "pause": audio.pause()
            case "seek": audio.seek(seconds)
            case "next": coast = (scene.id + 1) % 3
            case "prev": coast = (scene.id + 2) % 3
            default: break
            }
        } else if let target, let track {
            engine.sendCommand(to: target.id, action: action, position: seconds,
                               sourceId: track.sourceId ?? track.effectiveSourceId)
        }
    }

    private func schedule(_ minutes: Int) {
        sleep?.cancel()
        sleep = nil
        deadline = nil
        guard minutes > 0, let target else { return }
        let isLoop = local
        let key = track?.sourceId ?? track?.effectiveSourceId
        deadline = Date().addingTimeInterval(Double(minutes * 60))
        sleep = Task { @MainActor in
            do { try await Task.sleep(nanoseconds: UInt64(minutes) * 60_000_000_000) }
            catch { return }
            if isLoop { audio.pause() }
            else { engine.sendCommand(to: target.id, action: "pause", sourceId: key) }
            deadline = nil
            sleep = nil
        }
    }
}

private struct IsleSettings: View {
    @ObservedObject var engine: IsleEngine
    @ObservedObject var audio: IsleAudio
    @Binding var still: Bool
    @State private var name = ""
    @State private var address = ""
    @State private var status = ""
    #if os(macOS)
    @State private var screenPermGranted = MacScreenStreamHost.hasScreenRecordingPermission()
    @State private var axPermGranted = MacScreenStreamHost.hasAccessibilityPermission()
    #endif
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                IsleLogo()
                Text("声屿设置").font(.title2.bold())
                Spacer()
                Button("完成") { dismiss() }
            }.padding(22)
            Form {
                Section("本机") {
                    HStack {
                        TextField("设备名称", text: $name)
                        Button("保存") { engine.saveDeviceName(name); name = engine.deviceName }
                            .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                    }
                    #if os(macOS)
                    Toggle("登录时启动", isOn: Binding(get: { engine.autoStartEnabled }, set: { engine.setAutoStart($0) }))
                    Toggle("允许局域网设备远程睡眠/重启/关机", isOn: Binding(get: { engine.allowRemotePower }, set: { engine.setAllowRemotePower($0) }))
                    Toggle("允许局域网设备远程结束进程与启动应用", isOn: Binding(get: { engine.allowRemoteProcess }, set: { engine.setAllowRemoteProcess($0) }))
                    Toggle("允许局域网设备远程观看屏幕与键鼠操控", isOn: Binding(get: { engine.allowRemoteScreen }, set: { engine.setAllowRemoteScreen($0) }))
                    Toggle("后台自动同步局域网剪贴板（防回环）", isOn: Binding(get: { engine.autoClipboardSync }, set: { engine.setAutoClipboardSync($0) }))
                    HStack(spacing: 8) {
                        Button(screenPermGranted ? "屏幕录制 · 已授权" : "去授权屏幕录制") {
                            MacScreenStreamHost.requestScreenRecordingPermission()
                            MacScreenStreamHost.openPrivacySettings(pane: "screen")
                            screenPermGranted = MacScreenStreamHost.hasScreenRecordingPermission()
                        }
                        Button(axPermGranted ? "辅助功能 · 已授权" : "去授权键鼠控制") {
                            MacScreenStreamHost.requestAccessibilityPermission()
                            MacScreenStreamHost.openPrivacySettings(pane: "accessibility")
                            axPermGranted = MacScreenStreamHost.hasAccessibilityPermission()
                        }
                    }
                    #endif
                }
                Section("局域网 · \(engine.displayedLanName)") {
                    Button(engine.isScanning ? "正在搜索…" : "搜索附近设备") { engine.scanNearbyDevices() }
                    HStack {
                        TextField("设备 IP 地址", text: $address)
                        Button("直连") {
                            let ip = address.trimmingCharacters(in: .whitespacesAndNewlines)
                            status = "正在连接…"
                            Task {
                                let ok = await engine.connectManualIP(ip)
                                status = ok ? "已连接，可在设备菜单中切换" : "连接失败，请检查地址和网络"
                            }
                        }.disabled(address.isEmpty || status == "正在连接…")
                    }
                    if !status.isEmpty { Text(status).font(.footnote) }
                }
                Section("海岸") {
                    Toggle("静态海景", isOn: $still)
                    HStack {
                        Text("声景音量")
                        Slider(value: $audio.volume).accessibilityLabel("声景音量")
                    }
                    Text("拖动海上的帆船可以调整播放进度。切换设备或音源会取消定时暂停。")
                        .font(.footnote).foregroundStyle(.secondary)
                }
            }.formStyle(.grouped)
        }
        #if os(macOS)
        .frame(width: 465, height: 510)
        #endif
        .onAppear {
            name = engine.deviceName
            #if os(macOS)
            screenPermGranted = MacScreenStreamHost.hasScreenRecordingPermission()
            axPermGranted = MacScreenStreamHost.hasAccessibilityPermission()
            #endif
        }
        #if os(macOS)
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            screenPermGranted = MacScreenStreamHost.hasScreenRecordingPermission()
            axPermGranted = MacScreenStreamHost.hasAccessibilityPermission()
        }
        #endif
        .background(Color.night)
    }
}
