import SwiftUI
import AppKit

final class AppDelegate: NSObject, NSApplicationDelegate {
    var statusItem: NSStatusItem?
    var statusMenu: NSMenu?
    var popover: NSPopover?
    weak var engineRef: SyncEngine?
    let startMinimized = CommandLine.arguments.contains("--minimized")
    var onShowWindow: (() -> Void)?
    var onHideWindow: (() -> Void)?

    func applicationDidFinishLaunching(_ notification: Notification) {
        #if ISLE_PREVIEW
        DispatchQueue.main.asyncAfter(deadline: .now() + 4) {
            guard let view = NSApp.windows.first(where: { $0.canBecomeMain })?.contentView,
                  let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { exit(1) }
            view.cacheDisplay(in: view.bounds, to: rep)
            guard let data = rep.representation(using: .png, properties: [:]) else { exit(1) }
            do { try data.write(to: URL(fileURLWithPath: ProcessInfo.processInfo.environment["ISLE_RESULT"]!)) }
            catch { exit(1) }
            exit(0)
        }
        #endif
        NSApp.setActivationPolicy(.regular)
        NSApp.appearance = NSAppearance(named: .darkAqua)

        if let icnsPath = Bundle.main.path(forResource: "AppIcon", ofType: "icns"),
           let icon = NSImage(contentsOfFile: icnsPath) {
            NSApp.applicationIconImage = icon
        }

        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let btn = item.button {
            btn.image = NSImage(systemSymbolName: "sun.horizon.fill", accessibilityDescription: "声屿快捷控制")
            btn.toolTip = "左键：快捷控制浮窗  |  右键：菜单"
            btn.action = #selector(handleStatusBarClick(_:))
            btn.target = self
            btn.sendAction(on: [.leftMouseUp, .rightMouseUp])
        }
        let menu = NSMenu()
        menu.addItem(NSMenuItem(title: "快捷控制浮窗", action: #selector(togglePopoverAction), keyEquivalent: ""))
        menu.addItem(NSMenuItem(title: "打开聚合中控台", action: #selector(openControlHubWindow), keyEquivalent: "k"))
        menu.addItem(NSMenuItem(title: "打开声屿主窗口", action: #selector(showMainWindow), keyEquivalent: "o"))
        menu.addItem(NSMenuItem.separator())
        menu.addItem(NSMenuItem(title: "退出 声屿", action: #selector(quitApp), keyEquivalent: "q"))
        self.statusMenu = menu
        self.statusItem = item

        if startMinimized {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) { [weak self] in
                for win in NSApp.windows {
                    if win.canBecomeMain {
                        win.orderOut(nil)
                    }
                }
                self?.onHideWindow?()
            }
        } else {
            NSApp.activate(ignoringOtherApps: true)
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) { [weak self] in
                self?.onShowWindow?()
            }
        }
    }

    @objc private func handleStatusBarClick(_ sender: NSStatusBarButton) {
        if let ev = NSApp.currentEvent, ev.type == .rightMouseUp {
            popover?.performClose(nil)
            if let menu = statusMenu {
                statusItem?.popUpMenu(menu)
            }
            return
        }
        togglePopoverAction()
    }

    @objc func togglePopoverAction() {
        guard let btn = statusItem?.button, let engine = engineRef else {
            showMainWindow()
            return
        }
        if let pop = popover, pop.isShown {
            pop.performClose(nil)
            return
        }
        let pop = NSPopover()
        pop.behavior = .transient
        pop.animates = true
        pop.appearance = NSAppearance(named: .darkAqua)
        pop.contentViewController = NSHostingController(
            rootView: MenuBarQuickPopoverView(
                engine: engine,
                onOpenMain: { [weak self] in
                    self?.popover?.performClose(nil)
                    self?.showMainWindow()
                },
                onOpenHub: { [weak self] devId in
                    self?.popover?.performClose(nil)
                    self?.showMainWindow()
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) {
                        NotificationCenter.default.post(name: Notification.Name("SoundIsleOpenControlHub"), object: devId)
                    }
                },
                onQuit: { [weak self] in
                    self?.quitApp()
                }
            )
        )
        self.popover = pop
        pop.show(relativeTo: btn.bounds, of: btn, preferredEdge: .minY)
        pop.contentViewController?.view.window?.makeKey()
    }

    @objc func openControlHubWindow() {
        popover?.performClose(nil)
        showMainWindow()
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) {
            NotificationCenter.default.post(name: Notification.Name("SoundIsleOpenControlHub"), object: nil)
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        onHideWindow?()
        return false
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag {
            showMainWindow()
        }
        return true
    }

    @objc func showMainWindow() {
        popover?.performClose(nil)
        NSApp.activate(ignoringOtherApps: true)
        for win in NSApp.windows {
            if win.canBecomeMain {
                win.makeKeyAndOrderFront(nil)
            }
        }
        onShowWindow?()
    }

    @objc func quitApp() {
        Task { @MainActor [weak self] in
            self?.engineRef?.stop()
            NSApp.terminate(nil)
        }
    }

    func applicationWillTerminate(_ notification: Notification) {
        MainActor.assumeIsolated {
            engineRef?.stop()
        }
    }
}

@main
struct LanMediaControllerApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var appDelegate
    @StateObject private var engine = SyncEngine()
    @StateObject private var lifecycle = RenderLifecycle()

    var body: some Scene {
        WindowGroup("声屿") {
            ContentView(engine: engine, lifecycle: lifecycle)
                .onAppear {
                    appDelegate.engineRef = engine
                    lifecycle.onTierChanged = { tier in
                        engine.setForegroundUIActive(tier != .suspendedHidden)
                    }
                    appDelegate.onShowWindow = {
                        Task { @MainActor in
                            lifecycle.evaluate(delayed: false)
                            engine.setForegroundUIActive(true)
                        }
                    }
                    appDelegate.onHideWindow = {
                        Task { @MainActor in
                            lifecycle.markSuspended()
                            engine.setForegroundUIActive(false)
                        }
                    }
                    #if !ISLE_PREVIEW
                    engine.start()
                    #endif
                    if appDelegate.startMinimized {
                        lifecycle.markSuspended()
                        engine.setForegroundUIActive(false)
                    }
                }
        }
        .defaultSize(width: 1060, height: 686)
        .windowResizability(.contentMinSize)
        .windowStyle(.hiddenTitleBar)
        .commands {
            CommandGroup(replacing: .newItem) {}
            CommandGroup(after: .windowSize) {
                Button("聚合中控台") {
                    NotificationCenter.default.post(name: Notification.Name("SoundIsleOpenControlHub"), object: nil)
                }
                .keyboardShortcut("k", modifiers: .command)
            }
        }
    }
}
